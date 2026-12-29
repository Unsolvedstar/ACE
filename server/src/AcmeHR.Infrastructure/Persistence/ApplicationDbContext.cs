using AcmeHR.Domain.Entities;
using AcmeHR.Infrastructure.Identity;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace AcmeHR.Infrastructure.Persistence;

public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options), IDataProtectionKeyContext
{
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<Site> Sites => Set<Site>();
    public DbSet<Announcement> Announcements => Set<Announcement>();
    public DbSet<TimesheetEntry> TimesheetEntries => Set<TimesheetEntry>();
    public DbSet<TimesheetCorrectionRequest> TimesheetCorrectionRequests => Set<TimesheetCorrectionRequest>();
    public DbSet<ShiftChangeRequest> ShiftChangeRequests => Set<ShiftChangeRequest>();
    public DbSet<PostedScheduleDocument> PostedScheduleDocuments => Set<PostedScheduleDocument>();
    public DbSet<LeaveRequest> LeaveRequests => Set<LeaveRequest>();
    public DbSet<IncidentReport> IncidentReports => Set<IncidentReport>();
    public DbSet<IncidentReviewStep> IncidentReviewSteps => Set<IncidentReviewStep>();
    public DbSet<Policy> Policies => Set<Policy>();
    public DbSet<PolicyAcknowledgment> PolicyAcknowledgments => Set<PolicyAcknowledgment>();
    public DbSet<Certificate> Certificates => Set<Certificate>();
    public DbSet<PerformanceReview> PerformanceReviews => Set<PerformanceReview>();
    public DbSet<MedicalExamination> MedicalExaminations => Set<MedicalExamination>();
    public DbSet<PpeRequest> PpeRequests => Set<PpeRequest>();
    public DbSet<LegalAppointment> LegalAppointments => Set<LegalAppointment>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Attachment> Attachments => Set<Attachment>();
    public DbSet<Acknowledgment> Acknowledgments => Set<Acknowledgment>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<Space> Spaces => Set<Space>();
    public DbSet<SpaceMember> SpaceMembers => Set<SpaceMember>();
    public DbSet<Folder> Folders => Set<Folder>();
    public DbSet<Board> Boards => Set<Board>();
    public DbSet<BoardMember> BoardMembers => Set<BoardMember>();
    public DbSet<BoardTask> BoardTasks => Set<BoardTask>();
    public DbSet<KpiTemplate> KpiTemplates => Set<KpiTemplate>();
    public DbSet<KpiTemplateCategory> KpiTemplateCategories => Set<KpiTemplateCategory>();
    public DbSet<KpiTemplateItem> KpiTemplateItems => Set<KpiTemplateItem>();
    public DbSet<KpiAppraisal> KpiAppraisals => Set<KpiAppraisal>();
    public DbSet<KpiAppraisalItem> KpiAppraisalItems => Set<KpiAppraisalItem>();
    public DbSet<AgentConversation> AgentConversations => Set<AgentConversation>();
    public DbSet<AgentMessage> AgentMessages => Set<AgentMessage>();
    public DbSet<AgentActionAudit> AgentActionAudits => Set<AgentActionAudit>();
    public DbSet<AgentBoardSettings> AgentBoardSettings => Set<AgentBoardSettings>();
    public DbSet<Workflow> Workflows => Set<Workflow>();
    public DbSet<WorkflowRun> WorkflowRuns => Set<WorkflowRun>();
    public DbSet<WorkflowRunStep> WorkflowRunSteps => Set<WorkflowRunStep>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);
    }
}
