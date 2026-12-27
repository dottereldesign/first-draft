namespace MusicLab;

public sealed class CommunityRemixPermission
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string RecordingId { get; set; } = "";
    public string ItemId { get; set; } = "";
    public string OwnerId { get; set; } = "";
    public string RecipientId { get; set; } = "";
    public string Credit { get; set; } = "";
    public string Terms { get; set; } = "revocable-local-1";
    public DateTime Created { get; set; }
    public DateTime? Revoked { get; set; }
}

public sealed class CommunityQueue
{
    public string ProfileId { get; set; } = "";
    public List<string> Tracks { get; set; } = [];
    public string Current { get; set; } = "";
    public double Position { get; set; }
    public int Revision { get; set; }
}
public sealed class CommunityLink
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Kind { get; set; } = "crew";
    public string OwnerId { get; set; } = "";
    public string RecipientId { get; set; } = "";
    public string SubjectId { get; set; } = "";
    public string Hash { get; set; } = "";
    public DateTime Created { get; set; }
    public DateTime Expires { get; set; }
    public DateTime? Revoked { get; set; }
    public DateTime? Accepted { get; set; }
}
public sealed class CommunityReferral
{
    public string ProfileId { get; set; } = "";
    public string ReferrerId { get; set; } = "";
    public string LinkId { get; set; } = "";
    public DateTime Accepted { get; set; }
    public DateTime? Activated { get; set; }
    public DateTime? Rewarded { get; set; }
}
public sealed class CommunityNotice
{
    public string Id { get; set; } = "";
    public string ProfileId { get; set; } = "";
    public string Kind { get; set; } = "";
    public string SubjectId { get; set; } = "";
    public int Revision { get; set; }
    public string Title { get; set; } = "";
    public DateTime Due { get; set; }
    public DateTime? Delivered { get; set; }
}
public sealed class CommunityCredit
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string RecordingId { get; set; } = "";
    public string ProfileId { get; set; } = "";
    public string Role { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTime Created { get; set; }
    public DateTime? Accepted { get; set; }
    public DateTime? Withdrawn { get; set; }
}
public sealed class CommunityExposure
{
    public string ProfileId { get; set; } = "";
    public string RecordingId { get; set; } = "";
    public DateTime Day { get; set; }
}
public sealed class CommunitySeason
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "";
    public DateTime At { get; set; }
    public string BoundaryVersion { get; set; } = "";
    public List<CommunitySeasonRow> Rows { get; set; } = [];
}
public sealed class CommunitySeasonRow
{
    public string TerritoryId { get; set; } = "";
    public string RecordingId { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Crew { get; set; } = "";
    public int Votes { get; set; }
}
