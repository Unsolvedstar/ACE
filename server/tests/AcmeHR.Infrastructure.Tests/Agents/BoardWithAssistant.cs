using AcmeHR.Domain.Entities;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Agents;
using AcmeHR.Infrastructure.Persistence;

namespace AcmeHR.Infrastructure.Tests.Agents;

/// <summary>A board with two members, one of them the owner, and one task that the other one works on.</summary>
internal sealed class BoardWithAssistant
{
    public BoardWithAssistant(ApplicationDbContext dbContext)
    {
        Owner = dbContext.AddEmployee(EmployeeRole.HR);
        Member = dbContext.AddEmployee(EmployeeRole.Employee);
        Board = new Board { Id = Guid.NewGuid(), Name = "Site Safety Board", OwnerEmployeeId = Owner.Id };
        Board.Members.Add(new BoardMember { Id = Guid.NewGuid(), BoardId = Board.Id, EmployeeId = Owner.Id });
        Board.Members.Add(new BoardMember { Id = Guid.NewGuid(), BoardId = Board.Id, EmployeeId = Member.Id });
        dbContext.Boards.Add(Board);
        Task = new BoardTask
        {
            Id = Guid.NewGuid(),
            BoardId = Board.Id,
            Title = "Fix the handrail",
            AssigneeEmployeeId = Member.Id,
            CreatedByEmployeeId = Owner.Id,
        };
        dbContext.BoardTasks.Add(Task);
        dbContext.SaveChanges();
        Dispatcher = new AgentToolDispatcher(TestServices.BoardTasks(dbContext), dbContext);
    }

    public Employee Owner { get; }
    public Employee Member { get; }
    public Board Board { get; }
    public BoardTask Task { get; }
    public AgentToolDispatcher Dispatcher { get; }

    /// <summary>Puts the ids of this board in the place of TASK, OWNER and MEMBER.</summary>
    public string WithIds(string argumentsJson) => argumentsJson
        .Replace("TASK", Task.Id.ToString())
        .Replace("OWNER", Owner.Id.ToString())
        .Replace("MEMBER", Member.Id.ToString());
}
