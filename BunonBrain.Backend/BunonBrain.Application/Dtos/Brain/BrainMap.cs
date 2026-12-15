namespace BunonBrain.Application.Dtos.Brain;

// GET /api/brain/map: the whole software as one brain. Every part of the
// platform is a region of that brain (senses, memory, thinking, actions and
// the guard); each region shows what it reads, which AI or rules it uses,
// what it produces, which roles work with it and its live activity for one
// company. Regions the caller may not open are listed but "locked": their
// numbers are never sent.

/// <summary>The brain of one company.</summary>
public sealed record BrainMapResponse(
    Guid FactoryId,
    string FactoryCode,
    string FactoryName,
    DateTimeOffset GeneratedAt,
    /// <summary>What "week" counts cover, e.g. "last 7 days".</summary>
    string Window,
    BrainCore Core,
    IReadOnlyList<BrainRegion> Regions,
    IReadOnlyList<BrainFlow> Flows,
    IReadOnlyList<BrainSignal> Feed,
    IReadOnlyList<BrainRoleView> Roles);

/// <summary>The centre: the models and rule engines every region thinks with.</summary>
public sealed record BrainCore(
    string Name,
    IReadOnlyList<BrainModel> Models,
    int RegionCount,
    int LiveRegions,
    /// <summary>Signals that reached the brain in the window, over the regions the caller can open.</summary>
    long SignalsInWindow);

/// <summary>One AI model or rule engine in the core. <c>Status</c>: on, off or unknown.</summary>
public sealed record BrainModel(string Name, string Kind, string UsedFor, string Status);

/// <summary>
/// One part of the software. <c>Lobe</c>: sense, memory, think, act, guard.
/// <c>Status</c>: live (activity in the window), idle, off (turned off on this server) or locked (the caller may not open it; no numbers).
/// </summary>
public sealed record BrainRegion(
    string Id,
    string Name,
    string Lobe,
    /// <summary>The human-brain part it plays, e.g. "Eyes".</summary>
    string Organ,
    string What,
    IReadOnlyList<string> Ai,
    IReadOnlyList<string> Reads,
    IReadOnlyList<string> Produces,
    /// <summary>The permission that opens it.</summary>
    string Permission,
    /// <summary>Role ids that hold that permission.</summary>
    IReadOnlyList<string> Roles,
    string Href,
    string Status,
    long? Week,
    long? Total,
    string Unit,
    DateTimeOffset? LastAt,
    /// <summary>Health-private: only anonymised counts, small numbers hidden.</summary>
    bool Private);

/// <summary>A connection: a region feeding the core, the core feeding a region, or one region acting on another.</summary>
public sealed record BrainFlow(string From, string To, string Label, long? Week);

/// <summary>A recent signal through the brain (only from regions the caller can open).</summary>
public sealed record BrainSignal(DateTimeOffset At, string RegionId, string Text);

/// <summary>What one role reaches. <c>Reach</c>: full, department, own or none.</summary>
public sealed record BrainRoleView(string RoleId, string Name, string Reach, IReadOnlyList<string> Regions);
