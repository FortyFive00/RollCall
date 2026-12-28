using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Group;
using RollCall.Core;

namespace RollCall;

public interface IDutyReader
{
    /// <summary>Null outside duties, while loading and in PvP.</summary>
    DutySnapshot? Read();
}

/// <summary>Reads who is in the current duty: the party, the alliance and every other player in view. Game thread only.</summary>
public sealed unsafe class DutyReader(IClientState clientState, ICondition condition, IDutyState duty, IObjectTable objects, GameNames names) : IDutyReader
{
    public DutySnapshot? Read()
    {
        if (!clientState.IsLoggedIn || clientState.IsPvP
            || !condition.Any(ConditionFlag.BoundByDuty, ConditionFlag.BoundByDuty56, ConditionFlag.BoundByDuty95)
            || condition.Any(ConditionFlag.BetweenAreas, ConditionFlag.BetweenAreas51))
            return null;

        var zone = names.Zone((ushort)clientState.TerritoryType);
        var found = new Dictionary<(string, string), PlayerInfo>();

        // Characters in view come first: they carry the company tag and the current world.
        foreach (var character in objects.PlayerObjects.OfType<IPlayerCharacter>())
            Add(new PlayerInfo(
                character.Name.TextValue, names.World((ushort)character.HomeWorld.RowId), names.World((ushort)character.CurrentWorld.RowId),
                zone, names.Job((byte)character.ClassJob.RowId), character.CompanyTag.TextValue, (byte)character.ClassJob.RowId, InDuty: true));

        var manager = GroupManager.Instance();
        var group = manager == null ? null : manager->GetGroup(false);
        if (group != null)
        {
            foreach (ref var member in group->PartyMembers[..Math.Min((int)group->MemberCount, group->PartyMembers.Length)])
                Add(Describe(ref member, zone));
            if (group->IsAlliance)
            {
                foreach (ref var member in group->AllianceMembers)
                    Add(Describe(ref member, zone));
            }
        }

        var name = duty.ContentFinderCondition.ValueNullable?.Name.ExtractText() ?? "";
        if (name.Length == 0)
            name = zone;
        return new DutySnapshot(name.Length > 0 ? char.ToUpperInvariant(name[0]) + name[1..] : "Duty", [.. found.Values]);

        // No home world means an empty slot or an NPC companion.
        void Add(PlayerInfo info)
        {
            if (info.Name.Length > 0 && info.HomeWorld.Length > 0)
                found.TryAdd((info.Name, info.HomeWorld), info);
        }
    }

    private PlayerInfo Describe(ref PartyMember member, string zone) =>
        new(member.NameString, names.World(member.HomeWorld), "", zone, names.Job(member.ClassJob), "", member.ClassJob, InDuty: true);
}
