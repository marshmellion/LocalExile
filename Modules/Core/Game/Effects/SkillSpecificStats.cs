using GameServer.Core;

public static partial class Game
{
    // Skill-specific stats (fx_skill_stats): a character stat that acts as a general stat for one skill ("40% increased
    // Fireball Damage"). Where a skill's own stats are assembled (GemSupports.Rules, after supports) the character's
    // value is added to the skill's own stat so any downstream consumer reads it uniformly.
    sealed record SkillStatTable(object Rows, Dictionary<int, (uint Stat, uint Gives, double Scale)[]> ByEffect);
    static readonly SkillStatTable EmptySkillStats = new(new object(), []);
    static SkillStatTable _skillStats = EmptySkillStats;
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LeagueRuntime, SkillStatTable> _leagueSkillStats = new();

    static Dictionary<int, (uint Stat, uint Gives, double Scale)[]> SkillStatsByEffect(LeagueRuntime? league)
    {
        var rows = GameData.FxSkillStatsFor(league);
        if (rows.Count == 0 || !ClientTables.Has("GrantedEffects") || !ClientTables.Has("ActiveSkills"))
            return [];
        bool perLeague = GameData.HasFxOverlays && league is not null;
        var cached = perLeague && _leagueSkillStats.TryGetValue(league!, out var lCached) ? lCached : Volatile.Read(ref _skillStats);
        if (ReferenceEquals(cached.Rows, rows)) return cached.ByEffect;

        var active = ClientTables.Table("ActiveSkills");
        var byName = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        foreach (var effect in ClientTables.Table("GrantedEffects"))
        {
            void Name(string? name)
            {
                if (name is not { Length: > 0 }) return;
                if (!byName.TryGetValue(name, out var list)) byName[name] = list = [];
                if (!list.Contains(effect.Index)) list.Add(effect.Index);
            }
            Name(SnakeCaseSkillName(effect.Text("Id") ?? ""));
            if (effect.IntOrNull("ActiveSkill") is int key && active.Row(key) is { } skill)
                Name(skill.Text("Id")?.ToLowerInvariant());
        }

        var byEffect = new Dictionary<int, List<(uint, uint, double)>>();
        int valid = 0, unknown = 0;
        foreach (var row in rows)
        {
            if (!double.IsFinite(row.Scale) || Stats.Key(row.Stat) is not uint stat
                || Stats.Key(row.Gives) is not uint gives || !byName.TryGetValue(row.Skill, out var effects))
            {
                unknown++;
                continue;
            }
            valid++;
            foreach (int effect in effects)
            {
                if (!byEffect.TryGetValue(effect, out var list)) byEffect[effect] = list = [];
                list.Add((stat, gives, row.Scale));
            }
        }
        if (!perLeague && rows.Count > 0)
            Console.WriteLine($"[rules] {valid} skill-specific stat(s) for {byEffect.Count} skill(s) from the fx tables"
                + (unknown > 0 ? $"; {unknown} left out (unknown stat or skill)" : ""));

        var worked = new SkillStatTable(rows, byEffect.ToDictionary(p => p.Key, p => p.Value.ToArray()));
        if (perLeague) _leagueSkillStats.AddOrUpdate(league!, worked);
        else Volatile.Write(ref _skillStats, worked);
        return worked.ByEffect;
    }

    static string SnakeCaseSkillName(string id)
    {
        var text = new System.Text.StringBuilder(id.Length + 8);
        for (int i = 0; i < id.Length; i++)
        {
            if (i > 0 && char.IsUpper(id[i])) text.Append('_');
            text.Append(char.ToLowerInvariant(id[i]));
        }
        return text.ToString();
    }

    /// <summary>Adds character skill-specific stats (<c>fx_skill_stats</c>) onto a supported skill's own stat dictionary.</summary>
    public static void ApplySkillSpecificStats(Player player, int effect, Dictionary<uint, int> own, Func<uint, int> character)
    {
        if (!EffectRules.Enabled || !SkillStatsByEffect(LeagueFor(player)).TryGetValue(effect, out var rows)) return;
        foreach (var (stat, gives, scale) in rows)
            if (character(stat) is int value and not 0)
                own[gives] = ActorScale.Saturate((long)own.GetValueOrDefault(gives)
                    + (scale == 1 ? value : (long)Math.Round(value * scale, MidpointRounding.AwayFromZero)));
    }
}
