using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Common;

namespace AcmeHR.Infrastructure.Tests.Common;

public class DisplayTextTests
{
    [Fact]
    public void ToWords_WritesNamesTheWayPeopleDo()
    {
        Assert.Equal("Family Responsibility", LeaveType.FamilyResponsibility.ToWords());
        Assert.Equal("Annual", LeaveType.Annual.ToWords());
        Assert.Equal("In Progress", BoardTaskStatus.InProgress.ToWords());
        Assert.Equal("To Do", BoardTaskStatus.Todo.ToWords());
    }

    [Fact]
    public void Shorten_OnlyCutsWhatIsTooLong_AndNeverHalfAnEmoji()
    {
        Assert.Equal("Rockfall", "Rockfall".Shorten(8));
        Assert.Equal("Rockfa…", "Rockfall".Shorten(7));
        // A ⛏ takes one position, a 🚨 two.
        Assert.Equal("Rock…", "Rock🚨fall".Shorten(6));
        Assert.Equal("Rock🚨…", "Rock🚨fall".Shorten(7));
    }
}
