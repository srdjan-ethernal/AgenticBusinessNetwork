using Microsoft.EntityFrameworkCore;

namespace Agentic.Api.Data;

public sealed class AgenticDb(DbContextOptions<AgenticDb> options) : DbContext(options)
{
    public DbSet<Member> Members => Set<Member>();
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<Relationship> Relationships => Set<Relationship>();
    public DbSet<PolicyRecord> Policies => Set<PolicyRecord>();
    public DbSet<Intent> Intents => Set<Intent>();
    public DbSet<IntentMessage> Messages => Set<IntentMessage>();
    public DbSet<DecisionLog> Decisions => Set<DecisionLog>();
    public DbSet<AbuseReport> AbuseReports => Set<AbuseReport>();
    public DbSet<Contact> Contacts => Set<Contact>();
    public DbSet<OutboundEmail> Outbox => Set<OutboundEmail>();
    public DbSet<EmailOptOut> OptOuts => Set<EmailOptOut>();
    public DbSet<AiUsage> AiUsage => Set<AiUsage>();
    public DbSet<EmailToken> EmailTokens => Set<EmailToken>();
    public DbSet<MemberPhoto> Photos => Set<MemberPhoto>();
    public DbSet<OrgAdmin> OrgAdmins => Set<OrgAdmin>();
    public DbSet<ConnectionRequest> ConnectionRequests => Set<ConnectionRequest>();
    public DbSet<Post> Posts => Set<Post>();
    public DbSet<PostLike> PostLikes => Set<PostLike>();
    public DbSet<PostComment> PostComments => Set<PostComment>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<CompanyFollow> CompanyFollows => Set<CompanyFollow>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<DirectMessage> DirectMessages => Set<DirectMessage>();
    public DbSet<MemberBlock> Blocks => Set<MemberBlock>();
    public DbSet<Report> Reports => Set<Report>();
    public DbSet<JobPosting> Jobs => Set<JobPosting>();
    public DbSet<JobApplication> JobApplications => Set<JobApplication>();
    public DbSet<ModerationAction> ModerationLog => Set<ModerationAction>();
    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();
    public DbSet<Webhook> Webhooks => Set<Webhook>();
    public DbSet<WebhookDelivery> WebhookDeliveries => Set<WebhookDelivery>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Member>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.AgentAddress).IsUnique();
            e.HasIndex(x => x.Email).IsUnique();
            e.HasIndex(x => x.GoogleSubject).IsUnique();
        });
        b.Entity<Organization>().HasKey(x => x.Id);
        b.Entity<Relationship>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.MemberId, x.OtherId }).IsUnique();
        });
        b.Entity<PolicyRecord>().HasKey(x => x.OwnerId);
        b.Entity<Intent>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.RecipientId);
            e.HasIndex(x => x.SenderId);
            e.Ignore(x => x.EffectiveLane);
        });
        b.Entity<IntentMessage>().HasIndex(x => x.IntentId);
        b.Entity<DecisionLog>().HasIndex(x => x.IntentId);
        b.Entity<Contact>(e =>
        {
            e.HasIndex(x => x.OwnerId);
            e.HasIndex(x => x.InviteCode).IsUnique();
        });
        b.Entity<OutboundEmail>(e =>
        {
            e.HasIndex(x => x.Status);
            e.HasIndex(x => new { x.OwnerId, x.CreatedAt });
        });
        b.Entity<EmailOptOut>().HasKey(x => x.EmailHash);
        b.Entity<AiUsage>().HasIndex(x => x.CreatedAt);
        b.Entity<MemberPhoto>().HasKey(x => x.MemberId);
        b.Entity<OrgAdmin>(e =>
        {
            e.HasKey(x => new { x.OrgId, x.MemberId });
            e.HasIndex(x => x.MemberId);
        });
        b.Entity<Member>().HasIndex(x => x.OrgId);
        b.Entity<CompanyFollow>(e =>
        {
            e.HasKey(x => new { x.CompanyId, x.MemberId });
            e.HasIndex(x => x.MemberId);
        });
        b.Entity<ConnectionRequest>(e =>
        {
            e.HasIndex(x => new { x.ToId, x.Status });
            e.HasIndex(x => new { x.FromId, x.ToId });
        });
        b.Entity<Post>().HasIndex(x => new { x.AuthorId, x.CreatedAt });
        b.Entity<PostLike>().HasKey(x => new { x.PostId, x.MemberId });
        b.Entity<PostComment>().HasIndex(x => x.PostId);
        b.Entity<Notification>().HasIndex(x => new { x.MemberId, x.CreatedAt });
        b.Entity<EmailToken>(e =>
        {
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => new { x.MemberId, x.Purpose });
        });
        b.Entity<Intent>().HasIndex(x => x.BriefStatus);
        b.Entity<Conversation>(e =>
        {
            e.HasIndex(x => new { x.AId, x.BId }).IsUnique();
            e.HasIndex(x => x.BId);
        });
        b.Entity<DirectMessage>(e =>
        {
            e.HasIndex(x => x.ConversationId);
            e.HasIndex(x => new { x.FromId, x.At });
        });
        b.Entity<ApiKey>(e =>
        {
            e.HasIndex(x => x.Hash).IsUnique();
            e.HasIndex(x => x.MemberId);
        });
        b.Entity<Webhook>(e => e.HasIndex(x => x.MemberId));
        b.Entity<WebhookDelivery>(e =>
        {
            e.HasIndex(x => x.WebhookId);
            e.HasIndex(x => new { x.Status, x.NextAt });
        });
        b.Entity<JobPosting>(e => e.HasIndex(x => x.CompanyId));
        b.Entity<JobApplication>(e =>
        {
            e.HasIndex(x => new { x.JobId, x.MemberId }).IsUnique();
            e.HasIndex(x => x.MemberId);
            e.HasIndex(x => x.BriefStatus);
        });
        b.Entity<Report>(e =>
        {
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.SubjectId);
            e.HasIndex(x => new { x.ReporterId, x.At });
        });
        b.Entity<MemberBlock>(e =>
        {
            e.HasKey(x => new { x.MemberId, x.BlockedId });
            e.HasIndex(x => x.BlockedId);
        });
    }
}
