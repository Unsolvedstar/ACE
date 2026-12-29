using AcmeHR.Application.Boards;
using AcmeHR.Application.Folders;
using AcmeHR.Application.Spaces;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Boards;
using AcmeHR.Infrastructure.Folders;
using AcmeHR.Infrastructure.Notifications;
using AcmeHR.Infrastructure.Spaces;
using Xunit;

namespace AcmeHR.Infrastructure.Tests.Boards;

public class BoardServiceTests
{
    [Fact]
    public async Task Create_WithFolderId_DenormalizesSpaceIdOntoBoard()
    {
        using var dbContext = TestDbContextFactory.Create();
        var owner = dbContext.AddEmployee(EmployeeRole.LineManager);
        var spaceService = new SpaceService(dbContext, new NotificationService(dbContext));
        var space = await spaceService.CreateAsync(owner.Id, new CreateSpaceRequest("Ops", null, null, []));
        var folderService = new FolderService(dbContext);
        var folder = await folderService.CreateAsync(space.Value!.Id, owner.Id, new CreateFolderRequest(space.Value.Id, "Q1"));
        var boardService = new BoardService(dbContext, new NotificationService(dbContext));

        var result = await boardService.CreateAsync(
            owner.Id, new CreateBoardRequest("Conveyor Maintenance", null, null, null, folder.Value!.Id, BoardPriority.Normal, null, []));

        Assert.True(result.Succeeded);
        Assert.Equal(folder.Value.Id, result.Value!.FolderId);
        Assert.Equal(space.Value.Id, result.Value.SpaceId);
    }

    [Fact]
    public async Task Move_ToSpaceOnly_ClearsFolder()
    {
        using var dbContext = TestDbContextFactory.Create();
        var owner = dbContext.AddEmployee(EmployeeRole.LineManager);
        var spaceService = new SpaceService(dbContext, new NotificationService(dbContext));
        var space = await spaceService.CreateAsync(owner.Id, new CreateSpaceRequest("Ops", null, null, []));
        var folderService = new FolderService(dbContext);
        var folder = await folderService.CreateAsync(space.Value!.Id, owner.Id, new CreateFolderRequest(space.Value.Id, "Q1"));
        var boardService = new BoardService(dbContext, new NotificationService(dbContext));
        var board = await boardService.CreateAsync(
            owner.Id, new CreateBoardRequest("Conveyor Maintenance", null, null, null, folder.Value!.Id, BoardPriority.Normal, null, []));

        var result = await boardService.MoveAsync(board.Value!.Id, owner.Id, new MoveBoardRequest(space.Value.Id, null));

        Assert.True(result.Succeeded);
        Assert.Equal(space.Value.Id, result.Value!.SpaceId);
        Assert.Null(result.Value.FolderId);
    }

    [Fact]
    public async Task Move_ByNonOwner_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var owner = dbContext.AddEmployee(EmployeeRole.LineManager);
        var member = dbContext.AddEmployee(EmployeeRole.Employee);
        var boardService = new BoardService(dbContext, new NotificationService(dbContext));
        var board = await boardService.CreateAsync(
            owner.Id, new CreateBoardRequest("Conveyor Maintenance", null, null, null, null, BoardPriority.Normal, null, [member.Id]));

        var result = await boardService.MoveAsync(board.Value!.Id, member.Id, new MoveBoardRequest(null, null));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task DeleteFolder_FallsBackBoardToSpaceLevel_NotUnsorted()
    {
        using var dbContext = TestDbContextFactory.Create();
        var owner = dbContext.AddEmployee(EmployeeRole.LineManager);
        var spaceService = new SpaceService(dbContext, new NotificationService(dbContext));
        var space = await spaceService.CreateAsync(owner.Id, new CreateSpaceRequest("Ops", null, null, []));
        var folderService = new FolderService(dbContext);
        var folder = await folderService.CreateAsync(space.Value!.Id, owner.Id, new CreateFolderRequest(space.Value.Id, "Q1"));
        var boardService = new BoardService(dbContext, new NotificationService(dbContext));
        var board = await boardService.CreateAsync(
            owner.Id, new CreateBoardRequest("Conveyor Maintenance", null, null, null, folder.Value!.Id, BoardPriority.Normal, null, []));

        var deleteResult = await folderService.DeleteAsync(space.Value.Id, folder.Value.Id, owner.Id);
        Assert.True(deleteResult.Succeeded);

        var reloaded = await boardService.GetByIdAsync(board.Value!.Id, owner.Id);
        Assert.True(reloaded.Succeeded);
        Assert.Null(reloaded.Value!.FolderId);
        Assert.Equal(space.Value.Id, reloaded.Value.SpaceId);
    }

    // They couldn't be given tasks any more, and nobody else can add them back.
    [Fact]
    public async Task RemoveMember_TheOwner_IsRefused()
    {
        using var dbContext = TestDbContextFactory.Create();
        var owner = dbContext.AddEmployee(EmployeeRole.LineManager);
        var member = dbContext.AddEmployee(EmployeeRole.Employee);
        var service = new BoardService(dbContext, new NotificationService(dbContext));
        var board = (await service.CreateAsync(
            owner.Id, new CreateBoardRequest("Conveyor Maintenance", null, null, null, null, BoardPriority.Normal, null, [member.Id]))).Value!;

        Assert.Equal(
            "The owner can't be removed from their own board.", (await service.RemoveMemberAsync(board.Id, owner.Id, owner.Id)).Error);

        var left = (await service.RemoveMemberAsync(board.Id, owner.Id, member.Id)).Value!;
        Assert.Equal(owner.Id, Assert.Single(left.Members).EmployeeId);
    }

    [Fact]
    public async Task Members_WhoLeftTheCompany_CannotBeAdded()
    {
        using var dbContext = TestDbContextFactory.Create();
        var owner = dbContext.AddEmployee(EmployeeRole.LineManager);
        var gone = dbContext.AddEmployee(EmployeeRole.Employee);
        gone.IsActive = false;
        await dbContext.SaveChangesAsync();
        var service = new BoardService(dbContext, new NotificationService(dbContext));
        CreateBoardRequest With(params Guid[] members) => new("Conveyor Maintenance", null, null, null, null, BoardPriority.Normal, null, [.. members]);

        Assert.False((await service.CreateAsync(owner.Id, With(gone.Id))).Succeeded);

        var board = (await service.CreateAsync(owner.Id, With())).Value!;
        Assert.False((await service.AddMemberAsync(board.Id, owner.Id, new AddBoardMemberRequest(gone.Id))).Succeeded);
    }

    // Its members never agreed to have somebody else's board in there.
    [Fact]
    public async Task Board_CannotBePutIntoASpaceOfOthers()
    {
        using var dbContext = TestDbContextFactory.Create();
        var spaceOwner = dbContext.AddEmployee(EmployeeRole.LineManager);
        var outsider = dbContext.AddEmployee(EmployeeRole.LineManager);
        var spaceService = new SpaceService(dbContext, new NotificationService(dbContext));
        var space = (await spaceService.CreateAsync(spaceOwner.Id, new CreateSpaceRequest("Ops", null, null, []))).Value!;
        var folder = (await new FolderService(dbContext).CreateAsync(
            space.Id, spaceOwner.Id, new CreateFolderRequest(space.Id, "Q1"))).Value!;
        var service = new BoardService(dbContext, new NotificationService(dbContext));
        CreateBoardRequest In(Guid? spaceId, Guid? folderId) =>
            new("Conveyor Maintenance", null, null, spaceId, folderId, BoardPriority.Normal, null, []);

        Assert.False((await service.CreateAsync(outsider.Id, In(space.Id, null))).Succeeded);
        Assert.False((await service.CreateAsync(outsider.Id, In(null, folder.Id))).Succeeded);
        var board = (await service.CreateAsync(outsider.Id, In(null, null))).Value!;
        Assert.False((await service.MoveAsync(board.Id, outsider.Id, new MoveBoardRequest(space.Id, null))).Succeeded);
        Assert.False((await service.MoveAsync(board.Id, outsider.Id, new MoveBoardRequest(null, folder.Id))).Succeeded);

        await spaceService.AddMemberAsync(space.Id, spaceOwner.Id, new AddSpaceMemberRequest(outsider.Id));
        Assert.True((await service.MoveAsync(board.Id, outsider.Id, new MoveBoardRequest(null, folder.Id))).Succeeded);
    }
}
