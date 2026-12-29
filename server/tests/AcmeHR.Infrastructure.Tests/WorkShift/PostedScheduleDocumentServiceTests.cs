using AcmeHR.Application.Attachments;
using AcmeHR.Application.WorkShift;
using AcmeHR.Domain.Enums;
using AcmeHR.Infrastructure.Notifications;
using AcmeHR.Infrastructure.WorkShift;

namespace AcmeHR.Infrastructure.Tests.WorkShift;

public class PostedScheduleDocumentServiceTests
{
    [Fact]
    public async Task Delete_TakesItsFilesAlongAndLeavesThoseOfOthers()
    {
        using var dbContext = TestDbContextFactory.Create();
        var hr = dbContext.AddEmployee(EmployeeRole.HR);
        var storage = new InMemoryFileStorage();
        var files = TestServices.Attachments(dbContext, storage);
        var service = new PostedScheduleDocumentService(dbContext, new NotificationService(dbContext), files);
        async Task<Guid> PostAsync(string title, byte content)
        {
            var schedule = (await service.CreateAsync(hr.Id, new CreateScheduleDocumentRequest(title))).Value!;
            var uploaded = await files.UploadAsync(
                AttachmentEntityType.WorkShiftSchedule, schedule.Id, hr.Id,
                new UploadAttachmentRequest("shifts.pdf", "application/pdf", [content]));
            Assert.True(uploaded.Succeeded, uploaded.Error);
            return schedule.Id;
        }

        var july = await PostAsync("July", 7);
        await PostAsync("August", 8);

        Assert.True((await service.DeleteAsync(july)).Succeeded);

        Assert.Equal("August", Assert.Single(await service.GetAllAsync()).Title);
        Assert.Equal([8], Assert.Single(storage.Files).Value);
        Assert.Single(dbContext.Attachments);
    }
}
