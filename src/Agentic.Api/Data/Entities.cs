using System.Text.Json;
using Agentic.Api.Domain;

namespace Agentic.Api.Data;

/// <summary>A person or an agent-only subject on the network. Every member owns one agent address.</summary>
public sealed class Member
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "person";
    public string Headline { get; set; } = "";
    public string? OrgId { get; set; }
    public string AgentAddress { get; set; } = "";
    public int Reputation { get; set; } = 50;
    public int AbuseFlags { get; set; }
    public List<string> Verified { get; set; } = [];
    public string Template { get; set; } = "founder";
    /// <summary>Sign-in email for real accounts; null for seeded demo members (development sign-in only).</summary>
    public string? Email { get; set; }
    public string? PasswordHash { get; set; }
    /// <summary>Google account id ("sub") for members who sign in with Google.</summary>
    public string? GoogleSubject { get; set; }
    /// <summary>The email address is confirmed (for now: Google said so).</summary>
    public bool EmailVerified { get; set; }
    /// <summary>Changes when the password is reset or the member signs out everywhere; older sessions stop working.</summary>
    public string? SecurityStamp { get; set; }
    /// <summary>Daily email digest of what the agent screened (sent at the start of the owner's working day).</summary>
    public bool DigestEnabled { get; set; } = true;
    /// <summary>Email me when direct messages stay unread.</summary>
    public bool MessageEmails { get; set; } = true;
    public DateTime? LastDigestAt { get; set; }
    /// <summary>Lets the one-click link in a digest (or a message email) turn them off without signing in.</summary>
    public string? DigestToken { get; set; }
    /// <summary>Profile fields the web client renders (colors, about, experience…), stored as a JSON document.</summary>
    public string ProfileJson { get; set; } = "{}";
    public DateTime CreatedAt { get; set; }
    /// <summary>Set by a moderator: the member can't sign in and nobody sees them, their posts or their agent.</summary>
    public DateTime? SuspendedAt { get; set; }
    public string? SuspendedReason { get; set; }
}

public sealed class Organization
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Verified { get; set; }
    public string ProfileJson { get; set; } = "{}";
}

/// <summary>Directional edge: what <see cref="MemberId"/> knows about <see cref="OtherId"/>.</summary>
public sealed class Relationship
{
    public int Id { get; set; }
    public string MemberId { get; set; } = "";
    public string OtherId { get; set; } = "";
    public int Mutuals { get; set; }
    public int Prior { get; set; }
    public string Degree { get; set; } = "";
}

public sealed class PolicyRecord
{
    public string OwnerId { get; set; } = "";
    public int Version { get; set; }
    public string Json { get; set; } = "{}";
    public DateTime UpdatedAt { get; set; }

    public PolicyDocument Read() => JsonSerializer.Deserialize<PolicyDocument>(Json, Domain.Json.Web)!;
    public void Write(PolicyDocument doc)
    {
        Version = doc.Version;
        Json = JsonSerializer.Serialize(doc, Domain.Json.Web);
        UpdatedAt = DateTime.UtcNow;
    }
}

/// <summary>A Business Intent addressed to a recipient's agent, plus the recipient's current decision state.</summary>
public sealed class Intent
{
    public string Id { get; set; } = "";
    public string RecipientId { get; set; } = "";
    public string? SenderId { get; set; }
    public string SenderName { get; set; } = "";
    public string? SenderOrg { get; set; }

    public string Category { get; set; } = "other";
    public List<string> Tags { get; set; } = [];
    public string? Stage { get; set; }
    public double? Amount { get; set; }
    public string? Geo { get; set; }
    public string Objective { get; set; } = "";
    public string ValueProp { get; set; } = "";
    public string RequestedAction { get; set; } = "reply";
    public string Urgency { get; set; } = "normal";
    public string? Deadline { get; set; }
    public double? ValueScore { get; set; }
    public int? Templated { get; set; }
    public int Generic { get; set; }
    public string EvidenceJson { get; set; } = "[]";
    public string Text { get; set; } = "";
    public string? Note { get; set; }
    /// <summary>Seeded demo extras (brief, canned answers). Real intents get a generated brief.</summary>
    public string? DemoJson { get; set; }

    /// <summary>Model-written brief for the recipient: pending · ready · failed; null when there is none
    /// (demo intents, AI turned off, declined or blocked intents).</summary>
    public string? BriefStatus { get; set; }
    public string? BriefJson { get; set; }
    public string? BriefModel { get; set; }
    public DateTime? BriefAt { get; set; }
    public DateTime ReceivedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public string? SenderTokenHash { get; set; }

    // Latest agent evaluation (cache; the engine is the source of truth)
    public string Lane { get; set; } = Lanes.Medium;
    public int Score { get; set; }
    public int PolicyVersion { get; set; }

    // What the agent decided beyond the rules: the language model's reading of the owner's instructions, or
    // "keep it for the owner" when the rules can't tell what a message is about.
    public string? AgentLane { get; set; }
    public string? AgentWhy { get; set; }
    /// <summary>"pending" while the language model is reading it.</summary>
    public string? AgentState { get; set; }
    /// <summary>Written as a plain message (Messages or POST /v1/messages), not as a structured Knock.</summary>
    public bool ViaMessage { get; set; }
    /// <summary>The message is already in the conversation: it arrived there when it was sent, and the agent only sorts it.</summary>
    public bool InThread { get; set; }
    /// <summary>Marketing: declared by the sender, or selling by its content. Shown to the recipient; the basis for paid reach later.</summary>
    public bool Promotional { get; set; }

    // Recipient decision state
    public string? Status { get; set; }
    public string? LaneOverride { get; set; }
    public string? StatusDetail { get; set; }
    public string? AskedJson { get; set; }
    public bool Answered { get; set; }

    public List<EvidenceItem> GetEvidence() => JsonSerializer.Deserialize<List<EvidenceItem>>(EvidenceJson, Domain.Json.Web) ?? [];
    public void SetEvidence(IEnumerable<EvidenceItem> items) => EvidenceJson = JsonSerializer.Serialize(items.ToList(), Domain.Json.Web);
    public List<Question> GetAsked() => string.IsNullOrEmpty(AskedJson) ? [] : JsonSerializer.Deserialize<List<Question>>(AskedJson, Domain.Json.Web) ?? [];
    public string EffectiveLane => LaneOverride ?? AgentLane ?? Lane;
}

public sealed class IntentMessage
{
    public long Id { get; set; }
    public string IntentId { get; set; } = "";
    /// <summary>agent (recipient's agent), sender, or owner (the recipient in person).</summary>
    public string Who { get; set; } = "agent";
    /// <summary>question, answer, reply, decline, note.</summary>
    public string Kind { get; set; } = "note";
    public string Text { get; set; } = "";
    public string? EvidenceType { get; set; }
    public DateTime At { get; set; }
}

/// <summary>Append-only audit trail of every routing decision.</summary>
public sealed class DecisionLog
{
    public long Id { get; set; }
    public string IntentId { get; set; } = "";
    public string Lane { get; set; } = "";
    public int Score { get; set; }
    public string Action { get; set; } = "";
    public string Why { get; set; } = "";
    public int PolicyVersion { get; set; }
    public string Engine { get; set; } = "rules-1";
    public string Actor { get; set; } = "agent";
    public string AuditHash { get; set; } = "";
    public DateTime At { get; set; }
}

public sealed class AbuseReport
{
    public long Id { get; set; }
    public string IntentId { get; set; } = "";
    public string ReporterId { get; set; } = "";
    public string? SubjectId { get; set; }
    public string Reason { get; set; } = "";
    public DateTime At { get; set; }
}

/// <summary>A connection a member imported (LinkedIn export) and may invite. Private to its owner.</summary>
public sealed class Contact
{
    public int Id { get; set; }
    public string OwnerId { get; set; } = "";
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string? Email { get; set; }
    public string? Company { get; set; }
    public string? Position { get; set; }
    public string? LinkedInUrl { get; set; }
    public string? ConnectedOn { get; set; }
    /// <summary>new · invited (the member shared the link) · joined · member (already on the network) · opted_out</summary>
    public string Status { get; set; } = "new";
    /// <summary>Single-use code in the invite link; lets the contact join even while sign-up is invite-only.</summary>
    public string? InviteCode { get; set; }
    public DateTime? InvitedAt { get; set; }
    public int InviteCount { get; set; }
    public string? JoinedMemberId { get; set; }
    public DateTime ImportedAt { get; set; }
}

/// <summary>Queued email, sent by <c>EmailDispatcher</c> in the background with throttling and retries.</summary>
public sealed class OutboundEmail
{
    public int Id { get; set; }
    public string Kind { get; set; } = "";
    public string? OwnerId { get; set; }
    public int? ContactId { get; set; }
    public string To { get; set; } = "";
    public string? ReplyTo { get; set; }
    public string FromName { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Text { get; set; } = "";
    public string Html { get; set; } = "";
    public string? UnsubscribeUrl { get; set; }
    /// <summary>pending · sent · failed</summary>
    public string Status { get; set; } = "pending";
    public int Attempts { get; set; }
    public string? Error { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? SentAt { get; set; }
}

/// <summary>Addresses that asked not to receive invitations (SHA-256 of the lowercased address).</summary>
public sealed class EmailOptOut
{
    public string EmailHash { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

/// <summary>One language-model call: what it was for, who it was for, and what it cost.</summary>
public sealed class AiUsage
{
    public int Id { get; set; }
    public string Source { get; set; } = "";
    public string? MemberId { get; set; }
    public string Model { get; set; } = "";
    public int InputTokens { get; set; }
    public int OutputTokens { get; set; }
    public decimal CostUsd { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>Single-use link token sent by email (verify an address, reset a password). Only the hash is stored.</summary>
public sealed class EmailToken
{
    public int Id { get; set; }
    public string MemberId { get; set; } = "";
    /// <summary>verify · reset</summary>
    public string Purpose { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public string Email { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
}

/// <summary>A member's profile photo (already resized in the browser, at most 1 MB). Served at /api/members/{id}/photo.</summary>
public sealed class MemberPhoto
{
    public string MemberId { get; set; } = "";
    public string ContentType { get; set; } = "image/jpeg";
    public byte[] Bytes { get; set; } = [];
    public DateTime UpdatedAt { get; set; }
}

/// <summary>Who may manage a company page: edit it, read its inbox and set its policy.</summary>
public sealed class OrgAdmin
{
    public string OrgId { get; set; } = "";
    public string MemberId { get; set; } = "";
    public DateTime AddedAt { get; set; }
}

/// <summary>A member following a company page: its posts appear in the member's feed.</summary>
public sealed class CompanyFollow
{
    public string CompanyId { get; set; } = "";
    public string MemberId { get; set; } = "";
    public DateTime At { get; set; }
}

/// <summary>"Connect": pending until the other person accepts; accepting creates 1st-degree relationships both ways.</summary>
public sealed class ConnectionRequest
{
    public long Id { get; set; }
    public string FromId { get; set; } = "";
    public string ToId { get; set; } = "";
    public string? Note { get; set; }
    /// <summary>pending · accepted · ignored</summary>
    public string Status { get; set; } = "pending";
    public DateTime CreatedAt { get; set; }
}

/// <summary>A post by a member or a company page, shown on their profile and in their connections' feeds.</summary>
public sealed class Post
{
    public long Id { get; set; }
    public string AuthorId { get; set; } = "";
    public string Text { get; set; } = "";
    public string? ImageType { get; set; }
    public byte[]? Image { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class PostLike
{
    public long PostId { get; set; }
    public string MemberId { get; set; } = "";
    public DateTime At { get; set; }
}

public sealed class PostComment
{
    public long Id { get; set; }
    public long PostId { get; set; }
    public string AuthorId { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

/// <summary>Something that happened to a member: a connection request, an accepted request, a like or a comment.</summary>
public sealed class Notification
{
    public long Id { get; set; }
    public string MemberId { get; set; } = "";
    /// <summary>connect · accepted · like · comment · follow · application · job-interview · job-hired · job-rejected</summary>
    public string Kind { get; set; } = "";
    public string ActorId { get; set; } = "";
    public long? PostId { get; set; }
    public long? JobId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ReadAt { get; set; }
}

/// <summary>A direct conversation between two members (people or company pages). AId sorts before BId, so there is one per pair.</summary>
public sealed class Conversation
{
    public long Id { get; set; }
    public string AId { get; set; } = "";
    public string BId { get; set; } = "";
    public string StartedById { get; set; } = "";
    /// <summary>The Knock this conversation grew out of, when there was one.</summary>
    public string? IntentId { get; set; }
    public long LastId { get; set; }
    public DateTime LastAt { get; set; }
    public string LastFromId { get; set; } = "";
    public string LastText { get; set; } = "";
    /// <summary>The newest message was written by the AI assistant of <see cref="LastFromId"/>.</summary>
    public bool LastByAgent { get; set; }
    /// <summary>Where each side keeps the conversation when they moved it themselves: focused · other · spam. Null: the AI sorts it.</summary>
    public string? AFolder { get; set; }
    public string? BFolder { get; set; }
    // Newest message each side has read, and the newest one each side was emailed about.
    public long AReadId { get; set; }
    public long BReadId { get; set; }
    public long AMailedId { get; set; }
    public long BMailedId { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class DirectMessage
{
    public long Id { get; set; }
    public long ConversationId { get; set; }
    public string FromId { get; set; } = "";
    /// <summary>The admin who wrote it, when it was sent as a company page.</summary>
    public string? ById { get; set; }
    /// <summary>Written by the AI assistant of <see cref="FromId"/>, not by the person.</summary>
    public bool ByAgent { get; set; }
    public string Text { get; set; } = "";
    public DateTime At { get; set; }
}

/// <summary>A member blocked another: no messages, requests or Knocks between them, and neither sees the other's posts.</summary>
public sealed class MemberBlock
{
    public string MemberId { get; set; } = "";
    public string BlockedId { get; set; } = "";
    public DateTime At { get; set; }
}

/// <summary>Somebody told the moderators about a post, comment, message, Knock, job or member.</summary>
public sealed class Report
{
    public long Id { get; set; }
    public string ReporterId { get; set; } = "";
    /// <summary>post · comment · message · knock · job · member</summary>
    public string Kind { get; set; } = "";
    public string TargetId { get; set; } = "";
    /// <summary>Who is responsible for the reported thing.</summary>
    public string SubjectId { get; set; } = "";
    public string Reason { get; set; } = "";
    public string? Note { get; set; }
    /// <summary>The reported text as it was, in case it is edited or deleted.</summary>
    public string Snapshot { get; set; } = "";
    /// <summary>open · dismissed · removed · suspended</summary>
    public string Status { get; set; } = "open";
    public DateTime At { get; set; }
    public string? HandledById { get; set; }
    public DateTime? HandledAt { get; set; }
}

/// <summary>What a moderator did, to whom and why.</summary>
public sealed class ModerationAction
{
    public long Id { get; set; }
    public string AdminId { get; set; } = "";
    /// <summary>dismiss · remove · suspend · restore</summary>
    public string Action { get; set; } = "";
    public string Kind { get; set; } = "";
    public string TargetId { get; set; } = "";
    public string SubjectId { get; set; } = "";
    public string? Note { get; set; }
    public DateTime At { get; set; }
}

/// <summary>A job a company posted. Public while it is open; it closes by itself at <see cref="ExpiresAt"/>.</summary>
public sealed class JobPosting
{
    public long Id { get; set; }
    public string CompanyId { get; set; } = "";
    /// <summary>The admin who posted it.</summary>
    public string? CreatedById { get; set; }
    public string Title { get; set; } = "";
    public string Location { get; set; } = "";
    /// <summary>onsite · hybrid · remote</summary>
    public string Mode { get; set; } = "";
    public string Type { get; set; } = "";
    public string? Pay { get; set; }
    public string Description { get; set; } = "";
    /// <summary>Requirements, as JSON lists of short sentences. Applicants answer each one.</summary>
    public string MustJson { get; set; } = "[]";
    public string NiceJson { get; set; } = "[]";
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? ClosedAt { get; set; }
}

public sealed class JobApplication
{
    public long Id { get; set; }
    public long JobId { get; set; }
    public string MemberId { get; set; } = "";
    public string Letter { get; set; } = "";
    /// <summary>0 to 100 by the fixed rules in JobMatch; null when the job lists no requirements. Only sorts the list.</summary>
    public int? Score { get; set; }
    public string MatchJson { get; set; } = "[]";
    /// <summary>new · shortlisted · interview · hired · rejected</summary>
    public string Status { get; set; } = "new";
    /// <summary>What the company wrote with its decision; the applicant sees it.</summary>
    public string? Note { get; set; }
    public string? ById { get; set; }
    public DateTime At { get; set; }
    public DateTime? StatusAt { get; set; }
    /// <summary>Null (no summary) · pending · ready · failed</summary>
    public string? BriefStatus { get; set; }
    public string? BriefJson { get; set; }
}

/// <summary>A key for the public API. Only the hash is kept; the key itself is shown once, when it is made.</summary>
public sealed class ApiKey
{
    public long Id { get; set; }
    /// <summary>The person or company page the key acts as.</summary>
    public string MemberId { get; set; } = "";
    /// <summary>The person who made it (an admin, for a company page).</summary>
    public string? CreatedById { get; set; }
    public string Name { get; set; } = "";
    /// <summary>The first characters, to tell keys apart in a list.</summary>
    public string Prefix { get; set; } = "";
    public string Hash { get; set; } = "";
    /// <summary>"send": search, send and follow what was sent. "full": also the inbox, messages, posts and webhooks.</summary>
    public string Scope { get; set; } = "send";
    public DateTime CreatedAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
}

/// <summary>An HTTPS address that gets a signed POST when something happens.</summary>
public sealed class Webhook
{
    public long Id { get; set; }
    public string MemberId { get; set; } = "";
    public string? CreatedById { get; set; }
    public string Url { get; set; } = "";
    /// <summary>Signs every delivery, so the receiver can tell it is from us.</summary>
    public string Secret { get; set; } = "";
    public List<string> Events { get; set; } = [];
    public DateTime CreatedAt { get; set; }
    /// <summary>Deliveries that failed in a row; after too many the webhook is turned off.</summary>
    public int Failures { get; set; }
    public DateTime? DisabledAt { get; set; }
    public int? LastStatus { get; set; }
    public DateTime? LastAt { get; set; }
}

public sealed class WebhookDelivery
{
    public long Id { get; set; }
    public long WebhookId { get; set; }
    public string Event { get; set; } = "";
    public string Body { get; set; } = "";
    /// <summary>pending · sent · failed</summary>
    public string Status { get; set; } = "pending";
    public int Attempts { get; set; }
    public DateTime NextAt { get; set; }
    public DateTime CreatedAt { get; set; }
}
