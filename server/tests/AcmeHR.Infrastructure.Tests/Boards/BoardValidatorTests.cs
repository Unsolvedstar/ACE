using AcmeHR.Application.Boards;
using AcmeHR.Domain.Enums;

namespace AcmeHR.Infrastructure.Tests.Boards;

public class BoardValidatorTests
{
    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(99, 0, false)]
    [InlineData(0, 99, false)]
    public void PriorityAndStatus_MustBeOnesThatExist(int priority, int status, bool expected)
    {
        var request = new UpdateBoardRequest("Site Safety Board", null, false, (BoardPriority)priority, (BoardStatus)status, null);

        Assert.Equal(expected, new UpdateBoardRequestValidator().Validate(request).IsValid);
    }
}
