using GameServer.Core.Protocol.Login;

namespace GameServer.Core.Protocol.Instance;

/// <summary>
/// HeistContract component 153 (writer <c>0x1424ac540</c>, reader <c>0x1424ac770</c>):
/// <c>u32 LE Seed</c>, <c>u8 AreaLevel</c>, <c>u8 ObjectiveRow</c> (<c>HeistObjectives.dat</c>),
/// <c>u8 JobCount</c>, <c>u8 NpcCount</c>, <c>JobCount × (u8 JobRow, u8 JobLevel)</c>, <c>NpcCount × u8 NpcRow</c>.
/// </summary>
public sealed record HeistContractState(
    uint Seed,
    byte AreaLevel,
    byte ObjectiveRow,
    IReadOnlyList<HeistJob> Jobs,
    IReadOnlyList<byte>? Npcs = null)
{
    public IReadOnlyList<HeistJob> Jobs { get; init => field = Owned.List(value); } = Owned.List(Jobs);
    public IReadOnlyList<byte> Npcs { get; init => field = Owned.List(value ?? []); } = Owned.List(Npcs ?? []);

    internal void Write(BlobWriter writer)
    {
        if (Jobs.Count > 255 || Npcs.Count > 255)
            throw new ArgumentException("HeistContract exceeds native count fields");
        writer.U32(Seed).U8(AreaLevel).U8(ObjectiveRow).U8((byte)Jobs.Count).U8((byte)Npcs.Count);
        foreach (var job in Jobs) writer.U8(job.Row).U8(job.Level);
        foreach (byte npc in Npcs) writer.U8(npc);
    }
}

/// <summary>
/// HeistObjective component 156 (reader <c>0x1424f0710</c>):
/// <c>u8 AreaLevel</c> (<c>+0x18</c>), <c>i16 LE ValueBonus</c> (<c>+0x1c</c>).
/// </summary>
public sealed record HeistObjectiveState(byte AreaLevel, short ValueBonus = 0)
{
    internal void Write(BlobWriter writer) => writer.U8(AreaLevel).U16(unchecked((ushort)ValueBonus));
}
