using AcmeHR.Application.Agents;
using AcmeHR.Application.Announcements;
using AcmeHR.Application.Attachments;
using AcmeHR.Application.Auth;
using AcmeHR.Application.Boards;
using AcmeHR.Application.Certificates;
using AcmeHR.Application.Folders;
using AcmeHR.Application.Incidents;
using AcmeHR.Application.Kpi;
using AcmeHR.Application.Leave;
using AcmeHR.Application.LegalAppointments;
using AcmeHR.Application.Medical;
using AcmeHR.Application.Policies;
using AcmeHR.Application.Ppe;
using AcmeHR.Application.Sites;
using AcmeHR.Application.Spaces;
using AcmeHR.Application.Timesheet;
using AcmeHR.Application.Workflows;
using AcmeHR.Application.WorkShift;
using AcmeHR.Domain.Entities;
using FluentValidation;
using FluentValidation.Validators;

namespace AcmeHR.Infrastructure.Tests.Database;

/// <summary>
/// A text that is accepted has to fit into its column as well. Otherwise saving it ends in "something went wrong",
/// and nobody can tell from that that the text is too long.
/// </summary>
public class TextLengthTests
{
    // The record that each request ends up in, or null for texts that aren't saved.
    private static readonly Dictionary<Type, Type?> SavedIn = new()
    {
        [typeof(RegisterRequest)] = typeof(Employee),
        [typeof(CreateSiteRequest)] = typeof(Site),
        [typeof(UpdateSiteRequest)] = typeof(Site),
        [typeof(SubmitLeaveRequest)] = typeof(LeaveRequest),
        [typeof(ReviewLeaveRequest)] = typeof(LeaveRequest),
        [typeof(SubmitShiftChangeRequest)] = typeof(ShiftChangeRequest),
        [typeof(ReviewShiftChangeRequest)] = typeof(ShiftChangeRequest),
        [typeof(CreateScheduleDocumentRequest)] = typeof(PostedScheduleDocument),
        [typeof(SubmitTimesheetCorrectionRequest)] = typeof(TimesheetCorrectionRequest),
        [typeof(ReviewTimesheetCorrectionRequest)] = typeof(TimesheetCorrectionRequest),
        [typeof(SubmitPpeRequest)] = typeof(PpeRequest),
        [typeof(ReviewPpeRequest)] = typeof(PpeRequest),
        [typeof(SubmitLegalAppointmentRequest)] = typeof(LegalAppointment),
        [typeof(ReviewLegalAppointmentRequest)] = typeof(LegalAppointment),
        [typeof(RevokeLegalAppointmentRequest)] = typeof(LegalAppointment),
        [typeof(RecordMedicalExaminationRequest)] = typeof(MedicalExamination),
        [typeof(IssueCertificateRequest)] = typeof(Certificate),
        [typeof(CreatePolicyRequest)] = typeof(Policy),
        [typeof(CreateAnnouncementRequest)] = typeof(Announcement),
        [typeof(SubmitIncidentReportRequest)] = typeof(IncidentReport),
        [typeof(UpdateIncidentStatusRequest)] = typeof(IncidentReport),
        [typeof(CreateKpiTemplateRequest)] = typeof(KpiTemplate),
        [typeof(CreateKpiTemplateCategoryRequest)] = typeof(KpiTemplateCategory),
        [typeof(CreateKpiTemplateItemRequest)] = typeof(KpiTemplateItem),
        [typeof(CreateKpiAppraisalRequest)] = typeof(KpiAppraisal),
        [typeof(KpiItemScoreEntry)] = typeof(KpiAppraisalItem),
        [typeof(CreateSpaceRequest)] = typeof(Space),
        [typeof(UpdateSpaceRequest)] = typeof(Space),
        [typeof(CreateFolderRequest)] = typeof(Folder),
        [typeof(UpdateFolderRequest)] = typeof(Folder),
        [typeof(CreateBoardRequest)] = typeof(Board),
        [typeof(UpdateBoardRequest)] = typeof(Board),
        [typeof(CreateBoardTaskRequest)] = typeof(BoardTask),
        [typeof(UpdateBoardTaskRequest)] = typeof(BoardTask),
        [typeof(CreateWorkflowRequest)] = typeof(Workflow),
        [typeof(UpdateWorkflowRequest)] = typeof(Workflow),
        [typeof(SendAgentMessageRequest)] = typeof(AgentMessage),
        [typeof(RejectAgentActionRequest)] = typeof(AgentActionAudit),
        [typeof(SuggestTaskFieldsRequest)] = null, // A draft that only goes to the assistant.
        [typeof(UploadAttachmentRequest)] = null, // The service shortens the name of a file itself.
    };

    // Saved under another name.
    private static readonly Dictionary<(Type, string), string> SavedAs = new()
    {
        [(typeof(KpiItemScoreEntry), nameof(KpiItemScoreEntry.Comment))] = nameof(KpiAppraisalItem.Checkpoint1Comment),
        [(typeof(RejectAgentActionRequest), nameof(RejectAgentActionRequest.Reason))] = nameof(AgentActionAudit.ResultDetail),
    };

    // Only used to find or check something. Signatures are kept as pictures, and passwords by Identity.
    private static readonly HashSet<string> NotSaved =
    [
        "EmployeeNumber", "ManagerEmployeeNumber", "BlastingOfficerEmployeeNumber", "BlastingEngineerEmployeeNumber",
        "Email", "Password", "NewPassword", "SignaturePngBase64",
    ];

    public static TheoryData<Type> ValidatorsWithATextLimit() => new(
        typeof(RegisterRequestValidator).Assembly.GetTypes()
            .Where(type => typeof(IValidator).IsAssignableFrom(type) && !type.IsAbstract)
            .Where(type => Limits(type).Any(limit => !NotSaved.Contains(limit.Property) || type == typeof(RegisterRequestValidator))));

    private static IEnumerable<(string Property, int MaxLength)> Limits(Type validatorType)
    {
        var validator = (IValidator)Activator.CreateInstance(validatorType)!;
        return
            from property in validator.CreateDescriptor().GetMembersWithValidators()
            from rule in property
            where rule.Validator is ILengthValidator { Max: > 0 }
            select (property.Key, ((ILengthValidator)rule.Validator).Max);
    }

    [Theory]
    [MemberData(nameof(ValidatorsWithATextLimit))]
    public void EveryTextThatIsAccepted_FitsIntoItsColumn(Type validatorType)
    {
        using var dbContext = TestDbContextFactory.Create();
        var request = validatorType.BaseType!.GetGenericArguments()[0];
        Assert.True(SavedIn.TryGetValue(request, out var record), $"Add {request.Name} to the list above.");
        if (record is null)
        {
            return;
        }

        foreach (var (property, maxLength) in Limits(validatorType))
        {
            var column = dbContext.Model.FindEntityType(record)!.FindProperty(SavedAs.GetValueOrDefault((request, property), property));
            if (column is null)
            {
                Assert.True(NotSaved.Contains(property), $"{record.Name} has no {property}.");
                continue;
            }

            Assert.True(
                (column.GetMaxLength() ?? int.MaxValue) >= maxLength,
                $"{property} can have {maxLength} characters, but {record.Name} only has room for {column.GetMaxLength()}.");
        }
    }

    // The history of an incident has its own copy of the notes.
    [Fact]
    public void NotesOnAnIncident_AlsoFitIntoItsHistory()
    {
        using var dbContext = TestDbContextFactory.Create();
        int? MaxLength(Type record, string property) => dbContext.Model.FindEntityType(record)!.FindProperty(property)!.GetMaxLength();

        Assert.True(
            MaxLength(typeof(IncidentReviewStep), nameof(IncidentReviewStep.Notes))
                >= MaxLength(typeof(IncidentReport), nameof(IncidentReport.ReviewNotes)));
    }
}
