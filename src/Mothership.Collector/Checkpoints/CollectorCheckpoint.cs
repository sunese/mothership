namespace Mothership.Collector.Checkpoints;

/// <summary>
/// The collector's position in the inbox: the highest UID whose event has been appended.
/// Only valid while the mailbox keeps the same <paramref name="UidValidity"/>.
/// </summary>
public sealed record CollectorCheckpoint(uint UidValidity, uint LastUid);
