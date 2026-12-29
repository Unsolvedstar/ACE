using AcmeHR.Application.Attachments;
using AcmeHR.Application.Boards;
using AcmeHR.Domain.Entities;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Persistence;
using Xunit;

namespace AcmeHR.Infrastructure.Tests.Boards;

public class BoardTaskServiceTests
{
    private static (Board board, BoardTask task) CreateBoardWithTask(
        ApplicationDbContext dbContext, Employee owner, Employee assignee)
    {
        var board = new Board { Id = Guid.NewGuid(), Name = "Site Safety Board", OwnerEmployeeId = owner.Id };
        board.Members.Add(new BoardMember { Id = Guid.NewGuid(), BoardId = board.Id, EmployeeId = owner.Id });
        board.Members.Add(new BoardMember { Id = Guid.NewGuid(), BoardId = board.Id, EmployeeId = assignee.Id });
        dbContext.Boards.Add(board);

        var task = new BoardTask
        {
            Id = Guid.NewGuid(),
            BoardId = board.Id,
            Title = "Inspect conveyor belt",
            AssigneeEmployeeId = assignee.Id,
            CreatedByEmployeeId = owner.Id,
        };
        dbContext.BoardTasks.Add(task);
        dbContext.SaveChanges();

        return (board, task);
    }

    [Fact]
    public async Task ChangeStatus_ToDone_WithoutAttachment_Succeeds()
    {
        // Attaching proof of work is optional (a real mine's document handoff isn't always
        // practical) — an assignee must be able to mark a task done with no attachment at all.
        using var dbContext = TestDbContextFactory.Create();
        var owner = dbContext.AddEmployee(EmployeeRole.LineManager);
        var assignee = dbContext.AddEmployee(EmployeeRole.Employee);
        var (board, task) = CreateBoardWithTask(dbContext, owner, assignee);
        var service = TestServices.BoardTasks(dbContext);

        var result = await service.ChangeStatusAsync(
            board.Id, task.Id, assignee.Id, new ChangeTaskStatusRequest(BoardTaskStatus.Done));

        Assert.True(result.Succeeded);
        Assert.Equal(BoardTaskStatus.Done, result.Value!.Status);
        Assert.NotNull(result.Value.CompletedAtUtc);
    }

    [Fact]
    public async Task ChangeStatus_ToDone_WithAttachment_SucceedsAndSetsCompletedAtUtc()
    {
        using var dbContext = TestDbContextFactory.Create();
        var owner = dbContext.AddEmployee(EmployeeRole.LineManager);
        var assignee = dbContext.AddEmployee(EmployeeRole.Employee);
        var (board, task) = CreateBoardWithTask(dbContext, owner, assignee);
        dbContext.Attachments.Add(new Attachment
        {
            Id = Guid.NewGuid(),
            EntityType = AttachmentEntityType.BoardTask,
            EntityId = task.Id,
            FileName = "proof.jpg",
            StoredFileName = "stored.jpg",
            ContentType = "image/jpeg",
            SizeBytes = 10,
            UploadedByEmployeeId = assignee.Id,
        });
        dbContext.SaveChanges();
        var service = TestServices.BoardTasks(dbContext);

        var result = await service.ChangeStatusAsync(
            board.Id, task.Id, assignee.Id, new ChangeTaskStatusRequest(BoardTaskStatus.Done));

        Assert.True(result.Succeeded);
        Assert.Equal(BoardTaskStatus.Done, result.Value!.Status);
        Assert.NotNull(result.Value.CompletedAtUtc);
    }

    [Fact]
    public async Task ChangeStatus_ByNonOwnerNonAssignee_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var owner = dbContext.AddEmployee(EmployeeRole.LineManager);
        var assignee = dbContext.AddEmployee(EmployeeRole.Employee);
        var stranger = dbContext.AddEmployee(EmployeeRole.Employee);
        var (board, task) = CreateBoardWithTask(dbContext, owner, assignee);
        var service = TestServices.BoardTasks(dbContext);

        var result = await service.ChangeStatusAsync(
            board.Id, task.Id, stranger.Id, new ChangeTaskStatusRequest(BoardTaskStatus.InProgress));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task Create_ByNonOwnerMember_Succeeds()
    {
        // Any board member — not just the owner — must be able to create tasks.
        using var dbContext = TestDbContextFactory.Create();
        var owner = dbContext.AddEmployee(EmployeeRole.LineManager);
        var member = dbContext.AddEmployee(EmployeeRole.Employee);
        var board = new Board { Id = Guid.NewGuid(), Name = "Site Safety Board", OwnerEmployeeId = owner.Id };
        board.Members.Add(new BoardMember { Id = Guid.NewGuid(), BoardId = board.Id, EmployeeId = owner.Id });
        board.Members.Add(new BoardMember { Id = Guid.NewGuid(), BoardId = board.Id, EmployeeId = member.Id });
        dbContext.Boards.Add(board);
        dbContext.SaveChanges();
        var service = TestServices.BoardTasks(dbContext);

        var result = await service.CreateAsync(
            board.Id, member.Id, new CreateBoardTaskRequest("Check ventilation", null, null, null));

        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task Create_ByNonMember_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var owner = dbContext.AddEmployee(EmployeeRole.LineManager);
        var assignee = dbContext.AddEmployee(EmployeeRole.Employee);
        var stranger = dbContext.AddEmployee(EmployeeRole.Employee);
        var (board, _) = CreateBoardWithTask(dbContext, owner, assignee);
        var service = TestServices.BoardTasks(dbContext);

        var result = await service.CreateAsync(
            board.Id, stranger.Id, new CreateBoardTaskRequest("Check ventilation", null, null, null));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task Update_ByNonOwnerMember_Succeeds()
    {
        using var dbContext = TestDbContextFactory.Create();
        var owner = dbContext.AddEmployee(EmployeeRole.LineManager);
        var assignee = dbContext.AddEmployee(EmployeeRole.Employee);
        var (board, task) = CreateBoardWithTask(dbContext, owner, assignee);
        var service = TestServices.BoardTasks(dbContext);

        var result = await service.UpdateAsync(
            board.Id, task.Id, assignee.Id, new UpdateBoardTaskRequest("Inspect conveyor belt (updated)", null, assignee.Id, null));

        Assert.True(result.Succeeded);
        Assert.Equal("Inspect conveyor belt (updated)", result.Value!.Title);
    }

    [Fact]
    public async Task Update_ByNonMember_Fails()
    {
        using var dbContext = TestDbContextFactory.Create();
        var owner = dbContext.AddEmployee(EmployeeRole.LineManager);
        var assignee = dbContext.AddEmployee(EmployeeRole.Employee);
        var stranger = dbContext.AddEmployee(EmployeeRole.Employee);
        var (board, task) = CreateBoardWithTask(dbContext, owner, assignee);
        var service = TestServices.BoardTasks(dbContext);

        var result = await service.UpdateAsync(
            board.Id, task.Id, stranger.Id, new UpdateBoardTaskRequest("Hijacked title", null, assignee.Id, null));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task ChangeStatus_ByNonOwnerNonAssigneeMember_Succeeds()
    {
        // A board member who is neither the owner nor the assignee can still move a task —
        // completing tasks isn't limited to whoever created or was assigned it.
        using var dbContext = TestDbContextFactory.Create();
        var owner = dbContext.AddEmployee(EmployeeRole.LineManager);
        var assignee = dbContext.AddEmployee(EmployeeRole.Employee);
        var otherMember = dbContext.AddEmployee(EmployeeRole.Employee);
        var (board, task) = CreateBoardWithTask(dbContext, owner, assignee);
        dbContext.BoardMembers.Add(new BoardMember { Id = Guid.NewGuid(), BoardId = board.Id, EmployeeId = otherMember.Id });
        dbContext.SaveChanges();
        var service = TestServices.BoardTasks(dbContext);

        var result = await service.ChangeStatusAsync(
            board.Id, task.Id, otherMember.Id, new ChangeTaskStatusRequest(BoardTaskStatus.Done));

        Assert.True(result.Succeeded);
        Assert.Equal(BoardTaskStatus.Done, result.Value!.Status);
    }

    [Fact]
    public async Task ChangeStatus_MovedOutOfDone_ClearsCompletedAtUtc()
    {
        using var dbContext = TestDbContextFactory.Create();
        var owner = dbContext.AddEmployee(EmployeeRole.LineManager);
        var assignee = dbContext.AddEmployee(EmployeeRole.Employee);
        var (board, task) = CreateBoardWithTask(dbContext, owner, assignee);
        dbContext.Attachments.Add(new Attachment
        {
            Id = Guid.NewGuid(),
            EntityType = AttachmentEntityType.BoardTask,
            EntityId = task.Id,
            FileName = "proof.jpg",
            StoredFileName = "stored.jpg",
            ContentType = "image/jpeg",
            SizeBytes = 10,
            UploadedByEmployeeId = assignee.Id,
        });
        dbContext.SaveChanges();
        var service = TestServices.BoardTasks(dbContext);
        await service.ChangeStatusAsync(board.Id, task.Id, assignee.Id, new ChangeTaskStatusRequest(BoardTaskStatus.Done));

        var result = await service.ChangeStatusAsync(
            board.Id, task.Id, assignee.Id, new ChangeTaskStatusRequest(BoardTaskStatus.InProgress));

        Assert.True(result.Succeeded);
        Assert.Null(result.Value!.CompletedAtUtc);
    }

    [Theory]
    [InlineData(BoardTaskStatus.InProgress)]
    [InlineData(BoardTaskStatus.Done)]
    public async Task Create_InAnotherColumn_StartsThere(BoardTaskStatus status)
    {
        using var dbContext = TestDbContextFactory.Create();
        var owner = dbContext.AddEmployee(EmployeeRole.LineManager);
        var assignee = dbContext.AddEmployee(EmployeeRole.Employee);
        var (board, _) = CreateBoardWithTask(dbContext, owner, assignee);
        var service = TestServices.BoardTasks(dbContext);

        var created = await service.CreateAsync(
            board.Id, owner.Id, new CreateBoardTaskRequest("Check ventilation", null, null, null, status));

        Assert.Equal(status, created.Value!.Status);
        Assert.Equal(status == BoardTaskStatus.Done, created.Value.CompletedAtUtc is not null);
    }

    // Workflows and the assistant create tasks too, without the checks that a request from the portal goes through.
    [Fact]
    public async Task Create_WithoutAUsableTitle_IsRefused()
    {
        using var dbContext = TestDbContextFactory.Create();
        var owner = dbContext.AddEmployee(EmployeeRole.LineManager);
        var assignee = dbContext.AddEmployee(EmployeeRole.Employee);
        var (board, _) = CreateBoardWithTask(dbContext, owner, assignee);
        var service = TestServices.BoardTasks(dbContext);

        foreach (var title in new[] { "", "   ", new string('a', 201) })
        {
            var result = await service.CreateAsync(board.Id, owner.Id, new CreateBoardTaskRequest(title, null, null, null));
            Assert.Contains("Title", result.Error);
        }

        Assert.Single(dbContext.BoardTasks);
    }

    [Fact]
    public async Task Assigning_TellsTheNewAssignee_ButNobodyAboutWhatTheyDidThemselves()
    {
        using var dbContext = TestDbContextFactory.Create();
        var owner = dbContext.AddEmployee(EmployeeRole.LineManager);
        var assignee = dbContext.AddEmployee(EmployeeRole.Employee);
        var (board, task) = CreateBoardWithTask(dbContext, owner, assignee);
        var service = TestServices.BoardTasks(dbContext);
        async Task AssignAsync(Employee? to, Employee by) => Assert.True((await service.UpdateAsync(
            board.Id, task.Id, by.Id, new UpdateBoardTaskRequest(task.Title, "Edited", to?.Id, null))).Succeeded);

        await AssignAsync(assignee, by: owner); // Already theirs.
        await AssignAsync(null, by: owner);
        await AssignAsync(owner, by: owner);
        await service.CreateAsync(board.Id, owner.Id, new CreateBoardTaskRequest("Check ventilation", null, owner.Id, null));
        Assert.Empty(dbContext.Notifications);

        await AssignAsync(assignee, by: owner);
        var notification = Assert.Single(dbContext.Notifications);
        Assert.Equal(assignee.Id, notification.RecipientEmployeeId);
        Assert.Equal("You were assigned the task \"Inspect conveyor belt\".", notification.Message);
        Assert.Equal($"/kpi/boards/{board.Id}", notification.Link);
    }

    [Fact]
    public async Task Assigning_SomeoneWhoLeft_IsRefused_ButTheirOldTasksCanStillBeEdited()
    {
        using var dbContext = TestDbContextFactory.Create();
        var owner = dbContext.AddEmployee(EmployeeRole.LineManager);
        var assignee = dbContext.AddEmployee(EmployeeRole.Employee);
        var (board, task) = CreateBoardWithTask(dbContext, owner, assignee);
        assignee.IsActive = false;
        await dbContext.SaveChangesAsync();
        var service = TestServices.BoardTasks(dbContext);

        var created = await service.CreateAsync(
            board.Id, owner.Id, new CreateBoardTaskRequest("Check ventilation", null, assignee.Id, null));
        Assert.Equal("The assignee must be an active member of this board.", created.Error);

        var edited = await service.UpdateAsync(
            board.Id, task.Id, owner.Id, new UpdateBoardTaskRequest("Inspect both conveyor belts", null, assignee.Id, null));
        Assert.Equal("Inspect both conveyor belts", edited.Value!.Title);
    }

    // A second tap, or two people who move the same task.
    [Fact]
    public async Task ChangeStatus_ToTheSameAgain_KeepsTheCompletionDateAndTellsNobodyTwice()
    {
        using var dbContext = TestDbContextFactory.Create();
        var owner = dbContext.AddEmployee(EmployeeRole.LineManager);
        var assignee = dbContext.AddEmployee(EmployeeRole.Employee);
        var (board, task) = CreateBoardWithTask(dbContext, owner, assignee);
        var service = TestServices.BoardTasks(dbContext);
        var done = new ChangeTaskStatusRequest(BoardTaskStatus.Done);
        await service.ChangeStatusAsync(board.Id, task.Id, assignee.Id, done);
        var completedLastWeek = DateTime.UtcNow.AddDays(-7);
        task.CompletedAtUtc = completedLastWeek;
        await dbContext.SaveChangesAsync();

        var again = await service.ChangeStatusAsync(board.Id, task.Id, assignee.Id, done);

        Assert.Equal(completedLastWeek, again.Value!.CompletedAtUtc);
        Assert.Equal("\"Inspect conveyor belt\" was completed.", Assert.Single(dbContext.Notifications).Message);
    }

    [Fact]
    public async Task ChangeStatus_NamesTheColumnInWords()
    {
        using var dbContext = TestDbContextFactory.Create();
        var owner = dbContext.AddEmployee(EmployeeRole.LineManager);
        var assignee = dbContext.AddEmployee(EmployeeRole.Employee);
        var (board, task) = CreateBoardWithTask(dbContext, owner, assignee);
        var service = TestServices.BoardTasks(dbContext);

        await service.ChangeStatusAsync(board.Id, task.Id, owner.Id, new ChangeTaskStatusRequest(BoardTaskStatus.InProgress));
        await service.ChangeStatusAsync(board.Id, task.Id, owner.Id, new ChangeTaskStatusRequest(BoardTaskStatus.Todo));

        Assert.Equal(
            ["\"Inspect conveyor belt\" was moved to In Progress.", "\"Inspect conveyor belt\" was moved to To Do."],
            dbContext.Notifications.OrderBy(n => n.CreatedAtUtc).Select(n => n.Message));
    }

    [Fact]
    public async Task Delete_TakesItsFilesAlong()
    {
        using var dbContext = TestDbContextFactory.Create();
        var owner = dbContext.AddEmployee(EmployeeRole.LineManager);
        var assignee = dbContext.AddEmployee(EmployeeRole.Employee);
        var (board, task) = CreateBoardWithTask(dbContext, owner, assignee);
        var storage = new InMemoryFileStorage();
        await TestServices.Attachments(dbContext, storage).UploadAsync(
            AttachmentEntityType.BoardTask, task.Id, assignee.Id, new UploadAttachmentRequest("proof.jpg", "image/jpeg", [1, 2]));
        Assert.Single(storage.Files);

        Assert.True((await TestServices.BoardTasks(dbContext, storage).DeleteAsync(board.Id, task.Id, owner.Id)).Succeeded);

        Assert.Empty(storage.Files);
        Assert.Empty(dbContext.Attachments);
    }
}
