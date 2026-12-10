using GameServer.Core.Projectiles;
using GameServer.Core.World;

public static partial class Game
{
    internal const string IcestormEffect = "Icestorm";
    static bool IsFallingStorm(Player player, int effect) =>
        SkillsFor(player).EffectId(effect) is "Firestorm" or "FirestormAltX" or "FirestormAltY" or IcestormEffect;

    static int IcestormBaseDuration(int milliseconds, int intelligence, int msPer100Intelligence) =>
        ActorScale.Saturate(milliseconds + (long)(Math.Max(0, intelligence) / 100) * msPer100Intelligence);

    public sealed partial class ProjectileSession
    {
        sealed class FallingStormRun
        {
            public bool Replaced;
            public Action? RemoveArt;
        }
        readonly List<FallingStormRun> firestorms = [];
        readonly List<FallingStormRun> icestorms = [];
        const int FirestormSpreadRadius = 25;
        const int IcestormSpreadRadius = 22; // Drop radius from the 3.12 Icestorm rebalance.
        // Meteors has no periodic interval in its data; use the base storm's first landing delay.
        const double FirestormSingleMeteorDelay = .15;
        // Art/Models/Effects/meteor_shower/rig.amd: blast_01 (0, 1000ms), blast_02 (1, 1000ms),
        // drop_01 (2, 500ms, contact 0.5s), drop_02 (3, 500ms), drop_03 (4, 500ms).
        const double FirestormDropSeconds = .5;
        const uint FirestormLargeImpactClip = 0;
        const uint FirestormSmallImpactClip = 1;
        const uint FirestormLargeDropClip = 2;
        const uint FirestormSmallDropClip = 4;
        const string FirestormStormArt = "Metadata/Effects/Spells/meteor_shower/meteor_shower.ao";
        const string FirestormSmallStormArt = "Metadata/Effects/Spells/meteor_shower/meteor_shower_shards.ao";
        const string FirestormImpactArt = "Metadata/Effects/Spells/meteor_shower/meteor_aoe.ao";
        const string FirestormSmallImpactArt = "Metadata/Effects/Spells/meteor_shower/meteor_aoe_shards.ao";
        const string IcestormStormArt = "Metadata/Effects/Spells/ice_storm/icestorm_01.ao";
        const string IcestormImpactArt = "Metadata/Effects/Spells/ice_storm/ice_storm_impact.ao";

        readonly record struct FirestormPattern(int Radius, int Spread, int FirstRadius, double FirstDamage,
            double Duration, double Interval, int Limit, bool SingleMeteor, bool LargeFirst, int ArtVariation = 0);

        FirestormPattern FirestormAtRelease(int effect, SupportedGem source, IReadOnlyDictionary<uint, int> caster,
            IReadOnlyDictionary<uint, int>? areaOverride = null)
        {
            int Own(uint key) => source.Stats.GetValueOrDefault(key);
            int Caster(uint key) => caster.GetValueOrDefault(key);
            var area = areaOverride ?? source.Stats;
            string? effectId = SkillsFor(Player).EffectId(effect);
            int radius = SkillRadius(Player, area, spell: true, effect);
            double duration = SkillDurationModifiers.Seconds(Own(Stat.BaseSkillEffectDuration), Caster, Own)
                * Math.Max(0, 1 + Caster(Stat.FirestormDurationPlusPct) / 100d);
            double interval = Own(Stat.FireStormFireballDelayMs) / 1000d * Math.Max(.01,
                1 + (Own(Stat.FireStormFireballDelayPlusPct) + Caster(Stat.FireStormFireballDelayPlusPct)) / 100d);
            return new(radius, SkillRadius(Player, FirestormSpreadRadius, area, spell: true, effect, caster),
                (int)Math.Round(radius * SkillArea.RadiusMultiplier(Own(Stat.FirestormInitialImpactAreaOfEffectPlusPctFinal))),
                Math.Max(0, 1 + Own(Stat.FirestormInitialImpactDamagePlusPctFinal) / 100d),
                duration, interval, Own(Stat.FirestormMaxNumberOfStorms), effectId == "FirestormAltX", effectId == "Firestorm");
        }

        internal void ScheduleFallingStorm((ushort Id, int Effect, string Name, int Level, int Quality, uint Gem) gem,
            (int X, int Y) aim, double windup, Func<bool> current, SacrificeUse sacrifice, SkillCriticalRoll? critical,
            int repeat = 0, double damageMore = 1, SpawnedMonster? brandedTarget = null, PlacedAreaHit? placedHit = null,
            bool triggered = false, IReadOnlyDictionary<uint, int>? placedArea = null, TotemState.Totem? totem = null,
            ushort sequence = 0, bool allowDead = false, IReadOnlyList<(int X, int Y)>? suspendExtraAreas = null)
        {
            if (!Active || !current()) return;
            var source = SupportedSkill(Player, gem.Id);
            double beidatMore = CastingBeidatSpell(Player, gem.Id)?.More ?? 1;
            long release = Math.Max(Runtime.Now, ProjectileRuntime.Time(AreaTime(Player))) + ProjectileRuntime.Time(windup);
            Runtime.Schedule(release, () =>
            {
                if (!Active || !current() || !sacrifice.Current || !SameTriggerSource(source, SupportedSkill(Player, gem.Id))) return;
                var playerStats = totem is null ? CharacterPlayerStats(Player) : TotemCasterStats(CharacterPlayerStats(Player));
                int Own(uint key) => source.Stats.GetValueOrDefault(key);
                int Caster(uint key) => playerStats.GetValueOrDefault(key);
                var area = placedArea ?? source.Stats;
                if (repeat > 0 && area.GetValueOrDefault(SkillArea.IncreasedPerRepeat) is var perRepeat and not 0)
                    area = new Dictionary<uint, int>(area)
                    {
                        [SkillArea.Increase] = ActorScale.Saturate((long)area.GetValueOrDefault(SkillArea.Increase) + (long)perRepeat * repeat)
                    };
                string? effect = SkillsFor(Player).EffectId(gem.Effect);
                bool ice = effect == IcestormEffect;
                var casterOrigin = totem is not null ? Vector(totem.At) : Vector(Player.Walk.Position(AreaTime(Player)));
                int artVariation = SkillArtVariation(Player, gem.Gem);
                bool CanImpact() => Active && (allowDead || Player.PlayerLife > 0) && sacrifice.Current
                    && (placedHit is null && totem is null || current());
                if (!ice)
                {
                    var pattern = FirestormAtRelease(gem.Effect, source, playerStats, placedArea) with { ArtVariation = artVariation };
                    if (suspendExtraAreas is not null && !triggered && placedHit is null && totem is null)
                        SuspendFirestorm(gem, source, aim, suspendExtraAreas, pattern, damageMore, beidatMore);
                    ReleaseFirestorm(pattern, casterOrigin, aim, firestorms, CanImpact, (at, hitRadius, more) =>
                    {
                        if (placedHit is { } proxy)
                            proxy.Apply(Player, at, hitRadius, ProjectileWorldTime(Player), damageMore * more);
                        else if (totem is not null)
                            TotemNovaLocked(Player, this, totem, at, hitRadius, sequence, damageMore: damageMore * more, sharedCritical: critical);
                        else Enqueue(() => AreaSkillHitForUse(null, Player, gem.Id, gem, at, at, immediate: true, repeat: repeat,
                            damageMore: damageMore * more, radiusOverride: hitRadius, criticalRoll: critical, sacrifice: sacrifice,
                            triggeredCurrent: CanImpact, brandedTarget: brandedTarget, hitAndAilmentMore: beidatMore));
                    });
                    return;
                }
                int radius = SkillRadius(Player, area, spell: true, gem.Effect);
                double chilledGround = Own(Stat.FirestormDropGroundIceDurationMs) is int groundMs and > 0
                    ? SkillDurationModifiers.Seconds(groundMs, Caster, Own, DurationKinds(Player, gem.Effect)) : 0;
                var chillStats = chilledGround > 0 ? MergeSkillStats(playerStats, source.Stats) : null;
                int baseDuration = IcestormBaseDuration(Own(Stat.BaseSkillEffectDuration), Caster(Stat.Intelligence), Own(Stat.SkillEffectDurationPer100Int));
                double duration = SkillDurationModifiers.Seconds(baseDuration, Caster, Own, DurationKinds(Player, gem.Effect));
                double interval = Own(Stat.FireStormFireballDelayMs) / 1000d * Math.Max(.01,
                    1 + (Own(Stat.FireStormFireballDelayPlusPct) + Caster(Stat.FireStormFireballDelayPlusPct)) / 100d);
                int limit = Own(Stat.FirestormMaxNumberOfStorms);
                if (duration <= 0 || interval <= 0 || limit <= 0) return;
                int spread = SkillRadius(Player, IcestormSpreadRadius, area, spell: true, gem.Effect, playerStats);
                var run = new FallingStormRun();
                while (icestorms.Count >= limit)
                {
                    icestorms[0].Replaced = true;
                    icestorms[0].RemoveArt?.Invoke();
                    icestorms.RemoveAt(0);
                }
                icestorms.Add(run);
                if (GameServer.Core.Diagnostics.ServerTrace.Skills)
                    Console.WriteLine($"[icestorm] start at={aim} int={Caster(Stat.Intelligence)} seconds={duration:0.###} " +
                        $"interval={interval:0.###} radius={radius} spread={spread} active={icestorms.Count} totem={totem is not null}");
                long startNow = Runtime.Now;
                long end = startNow + ProjectileRuntime.Time(duration);
                long spacing = Math.Max(1, ProjectileRuntime.Time(interval));
                Effect(aim.X, aim.Y, IcestormStormArt, ProjectileRuntime.Time(duration), spread,
                    captureRemoval: remove => run.RemoveArt = remove);
                var rng = AreaRng(Player);
                for (long due = startNow + spacing; due <= end; due += spacing)
                {
                    double angle = rng.NextDouble() * Math.Tau;
                    double distance = Math.Sqrt(rng.NextDouble()) * spread;
                    (int X, int Y) at = (aim.X + (int)Math.Round(Math.Cos(angle) * distance),
                        aim.Y + (int)Math.Round(Math.Sin(angle) * distance));
                    long iceDropStart = Math.Max(startNow, due - ProjectileRuntime.Time(.25));
                    double iceFall = Math.Max(.1, (due - iceDropStart) / (double)ProjectileRuntime.QuantaPerSecond);
                    Runtime.Schedule(iceDropStart, () =>
                    {
                        if (run.Replaced || !CanImpact()) return;
                        SlantedRainArt(casterOrigin, Vector(at), IcestormStormArt, iceFall, iceFall + .15,
                            slantCells: 18 * (iceFall / .25), jitterRadians: .15);
                    });
                    Runtime.Schedule(due, () =>
                    {
                        if (run.Replaced || !CanImpact()) return;
                        Effect(at.X, at.Y, IcestormImpactArt, ProjectileRuntime.Time(.45), radius);
                        if (chillStats is not null)
                            PlaceSkillChillingGroundLocked(Player, at, radius, chilledGround, chillStats,
                                proxy: placedHit is not null || totem is not null);
                        if (placedHit is { } proxy)
                            proxy.Apply(Player, at, radius, ProjectileWorldTime(Player), damageMore);
                        else if (totem is not null)
                            TotemNovaLocked(Player, this, totem, at, radius, sequence, damageMore: damageMore, sharedCritical: critical);
                        else Enqueue(() => AreaSkillHitForUse(null, Player, gem.Id, gem, at, at, immediate: true, repeat: repeat,
                            damageMore: damageMore, radiusOverride: radius, criticalRoll: critical, sacrifice: sacrifice,
                            triggeredCurrent: CanImpact, brandedTarget: brandedTarget, hitAndAilmentMore: beidatMore,
                            triggeredSpellSource: source));
                    });
                }
                Runtime.Schedule(end, () => icestorms.Remove(run));
            });
        }

        long ReleaseFirestorm(FirestormPattern pattern, ProjectileVector casterOrigin, (int X, int Y) aim, List<FallingStormRun> storms,
            Func<bool> current, Action<(int X, int Y), int, double> hit)
        {
            string largeDropArt = Art.AnimatedInPlaceOf(FirestormStormArt, pattern.ArtVariation);
            string smallDropArt = Art.AnimatedInPlaceOf(FirestormSmallStormArt, pattern.ArtVariation);
            string impactArt = Art.AnimatedInPlaceOf(FirestormImpactArt, pattern.ArtVariation);
            string smallImpactArt = Art.AnimatedInPlaceOf(FirestormSmallImpactArt, pattern.ArtVariation);

            void EmitImpactExplosion((int X, int Y) at, int hitRadius, bool large) =>
                Effect(at.X, at.Y, large ? impactArt : smallImpactArt,
                    ProjectileRuntime.Time(large ? 1.0 : .75), hitRadius,
                    startClip: large ? FirestormLargeImpactClip : FirestormSmallImpactClip);

            if (pattern.SingleMeteor)
            {
                SlantedRainArt(casterOrigin, Vector(aim), largeDropArt, FirestormDropSeconds, FirestormDropSeconds + .15,
                    slantCells: 30, clip: FirestormLargeDropClip, jitterRadians: .08);
                long landing = Runtime.Now + ProjectileRuntime.Time(FirestormDropSeconds);
                Runtime.Schedule(landing, () =>
                {
                    if (!current()) return;
                    EmitImpactExplosion(aim, pattern.Radius, large: true);
                    hit(aim, pattern.Radius, 1);
                });
                return landing;
            }
            if (pattern.Duration <= 0 || pattern.Interval <= 0 || pattern.Limit <= 0) return Runtime.Now;
            var run = new FallingStormRun();
            while (storms.Count >= pattern.Limit)
            {
                storms[0].Replaced = true;
                storms[0].RemoveArt?.Invoke();
                storms.RemoveAt(0);
            }
            storms.Add(run);
            long startNow = Runtime.Now;
            long duration = ProjectileRuntime.Time(pattern.Duration);
            long end = startNow + duration;
            long spacing = Math.Max(1, ProjectileRuntime.Time(pattern.Interval));
            long dropQuanta = ProjectileRuntime.Time(FirestormDropSeconds);
            bool firstIsLarge = pattern.LargeFirst;
            for (long due = startNow + spacing; due <= end; due += spacing)
            {
                bool large = firstIsLarge;
                firstIsLarge = false;
                var dropAt = large ? aim : RandomImpact();
                int hitRadius = large ? pattern.FirstRadius : pattern.Radius;
                double impactMore = large ? pattern.FirstDamage : 1;
                long dropStart = Math.Max(startNow, due - dropQuanta);
                double actualFall = large ? FirestormDropSeconds
                    : Math.Max(.15, (due - dropStart) / (double)ProjectileRuntime.QuantaPerSecond);
                double slant = (large ? 28 : 22) * Math.Min(1, actualFall / FirestormDropSeconds);
                string dropArt = large ? largeDropArt : smallDropArt;
                uint dropClip = large ? FirestormLargeDropClip : FirestormSmallDropClip;
                Runtime.Schedule(dropStart, () =>
                {
                    if (run.Replaced || !current()) return;
                    SlantedRainArt(casterOrigin, Vector(dropAt), dropArt, actualFall, actualFall + .15,
                        slantCells: slant, clip: dropClip, jitterRadians: large ? .10 : .15);
                });
                if (large && due < startNow + dropQuanta)
                {
                    // Deal the initial hit on the skill's own cadence while syncing the giant meteor explosion to touchdown.
                    Runtime.Schedule(due, () =>
                    {
                        if (run.Replaced || !current()) return;
                        hit(dropAt, hitRadius, impactMore);
                    });
                    Runtime.Schedule(startNow + dropQuanta, () =>
                    {
                        if (!current()) return;
                        EmitImpactExplosion(dropAt, hitRadius, large: true);
                    });
                }
                else
                {
                    Runtime.Schedule(due, () =>
                    {
                        if (run.Replaced || !current()) return;
                        EmitImpactExplosion(dropAt, hitRadius, large);
                        hit(dropAt, hitRadius, impactMore);
                    });
                }
            }
            Runtime.Schedule(end, () => storms.Remove(run));
            return end;

            (int X, int Y) RandomImpact()
            {
                var rng = AreaRng(Player);
                double angle = rng.NextDouble() * Math.Tau;
                double distance = Math.Sqrt(rng.NextDouble()) * pattern.Spread;
                return (aim.X + (int)Math.Round(Math.Cos(angle) * distance), aim.Y + (int)Math.Round(Math.Sin(angle) * distance));
            }
        }

        void SuspendFirestorm((ushort Id, int Effect, string Name, int Level, int Quality, uint Gem) gem, SupportedGem spell,
            (int X, int Y) aim, IReadOnlyList<(int X, int Y)> extraAreas, FirestormPattern pattern,
            double damageMore, double hitAndAilmentMore)
        {
            if (SuspendInTimeSourceFor(gem.Effect, spell) is not { } suspension
                || CaptureSuspendedAreaSpell(gem.Id, spell, area: true, addedChaos: 0) is not { } snapshot) return;

            var from = Player.Walk.Position(ProjectileWorldTime(Player));
            QueueSuspendedMirage(suspension, gem.Effect, gem.Level, spell.Stats, from, aim, (id, body) =>
            {
                bool Current() => Active && Player.PlayerLife > 0
                    && ReferenceEquals(Player.Area.Monsters.GetValueOrDefault(id), body);
                var saved = snapshot with { Actor = id, Origin = from };
                var critical = new SkillCriticalRoll(saved.CriticalExtraRolls);
                var storms = new List<FallingStormRun>();
                long end = Runtime.Now;
                foreach (var centre in extraAreas.Prepend(aim))
                    end = Math.Max(end, ReleaseFirestorm(pattern, Vector(body.Walk.Position(AreaTime(Player))), centre, storms, Current, Impact));
                return Task.FromResult(end);

                void Impact((int X, int Y) at, int radius, double more) =>
                    ReplayDelayedMirageHit(gem, saved, at, radius, critical, Current, damageMore * more,
                        hitAndAilmentMore * suspension.More);
            });
        }
    }
}
