using GameServer.Core.Projectiles;
using GameServer.Core.World;

public static partial class Game
{
    internal const string IcestormEffect = "Icestorm";
    static bool IsFallingStorm(Player player, int effect) =>
        SkillsFor(player).EffectId(effect) is "Firestorm" or "FirestormAltX" or "FirestormAltY" or "VaalFirestorm" or IcestormEffect;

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

        internal void ScheduleFallingStorm((ushort Id, int Effect, string Name, int Level, int Quality, uint Gem) gem,
            (int X, int Y) aim, double windup, Func<bool> current, SacrificeUse sacrifice, SkillCriticalRoll? critical,
            int repeat = 0, double damageMore = 1, SpawnedMonster? brandedTarget = null, PlacedAreaHit? placedHit = null,
            bool triggered = false, IReadOnlyDictionary<uint, int>? placedArea = null, TotemState.Totem? totem = null,
            ushort sequence = 0, bool allowDead = false)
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
                bool vaal = effect == "VaalFirestorm";
                int radius = SkillRadius(Player, area, spell: true, gem.Effect);
                int artVariation = SkillArtVariation(Player, gem.Gem);
                string largeDropArt = ice ? IcestormStormArt : Art.AnimatedInPlaceOf(FirestormStormArt, artVariation);
                string smallDropArt = ice ? IcestormStormArt : Art.AnimatedInPlaceOf(FirestormSmallStormArt, artVariation);
                string impactArt = ice ? IcestormImpactArt : Art.AnimatedInPlaceOf(FirestormImpactArt, artVariation);
                string smallImpactArt = ice ? IcestormImpactArt : Art.AnimatedInPlaceOf(FirestormSmallImpactArt, artVariation);
                var casterOrigin = totem is not null ? Vector(totem.At) : Vector(Player.Walk.Position(AreaTime(Player)));
                double chilledGround = ice && Own(Stat.FirestormDropGroundIceDurationMs) is int groundMs and > 0
                    ? SkillDurationModifiers.Seconds(groundMs, Caster, Own, DurationKinds(Player, gem.Effect)) : 0;
                var chillStats = chilledGround > 0 ? MergeSkillStats(playerStats, source.Stats) : null;
                double burningGround = vaal && Own(Stat.FirestormDropBurningGroundDurationMs) is int burnMs and > 0
                    ? SkillDurationModifiers.Seconds(burnMs, Caster, Own, DurationKinds(Player, gem.Effect)) : 0;
                double burningDps = 0;
                if (burningGround > 0)
                {
                    var merged = MergeSkillStats(playerStats, source.Stats);
                    int Merged(uint key) => merged.GetValueOrDefault(key);
                    double baseDps = Own(Stat.BaseFireDamageToDealPerMinute) / 60d;
                    if (baseDps > 0 && !DamageStats.Prohibited(DamageType.Fire, Merged))
                    {
                        double increased = (double)Merged(Stat.DamagePlusPct) + Merged(Stat.FireDamagePlusPct)
                            + Merged(Stat.ElementalDamagePlusPct) + Merged(Stat.AreaDamagePlusPct)
                            + Merged(Stat.DamageOverTimePlusPct) + Merged(Stat.FireDamageOverTimePlusPct)
                            + Merged(Stat.BurnDamagePlusPct);
                        double dotMult = Math.Max(0, 1 + ((double)Merged(Stat.DotMultiplierPlus) + Merged(Stat.FireDotMultiplierPlus)) / 100d);
                        burningDps = baseDps * Math.Max(0, 1 + increased / 100d)
                            * DamageStats.ElementalMore(Merged(Stat.CombinedElementalDamagePlusPctFinal))
                            * dotMult * DamageStats.SkillDotMore(DamageType.Fire, Merged) * damageMore * beidatMore;
                    }
                }
                if (effect == "FirestormAltX")
                {
                    SlantedRainArt(casterOrigin, Vector(aim), largeDropArt, FirestormDropSeconds, FirestormDropSeconds + .15,
                        slantCells: 30, clip: FirestormLargeDropClip, jitterRadians: .08);
                    Runtime.Schedule(Runtime.Now + ProjectileRuntime.Time(FirestormDropSeconds), () =>
                    {
                        if (CanImpact()) ImpactAt(aim, radius, damageMore, large: true, emitExplosion: true);
                    });
                    return;
                }
                if (vaal)
                {
                    int meteors = Math.Max(1, Own(Stat.VaalFirestormNumberOfMeteors));
                    double vaalInterval = Math.Max(.05, Own(Stat.FireStormFireballDelayMs) / 1000d * Math.Max(.01,
                        1 + (Own(Stat.FireStormFireballDelayPlusPct) + Caster(Stat.FireStormFireballDelayPlusPct)) / 100d));
                    int vaalRadius = (int)Math.Round(radius * SkillArea.RadiusMultiplier(Own(Stat.VaalFirestormGemExplosionAreaOfEffectPlusPctFinal)));
                    int vaalSpread = SkillRadius(Player, FirestormSpreadRadius, area, spell: true, gem.Effect, playerStats);
                    long vaalSpacing = Math.Max(1, ProjectileRuntime.Time(vaalInterval));
                    long vaalDropQuanta = ProjectileRuntime.Time(FirestormDropSeconds);
                    double startAngle = AreaRng(Player).NextDouble() * Math.Tau;
                    for (int i = 0; i < meteors; i++)
                    {
                        int index = i;
                        double t = meteors <= 1 ? 0 : 1 - (double)index / (meteors - 1);
                        double angle = startAngle + index * 1.15;
                        double dist = t * vaalSpread;
                        (int X, int Y) dropAt = index == meteors - 1 ? aim
                            : (aim.X + (int)Math.Round(Math.Cos(angle) * dist), aim.Y + (int)Math.Round(Math.Sin(angle) * dist));
                        long fallAt = Runtime.Now + index * vaalSpacing;
                        Runtime.Schedule(fallAt, () =>
                        {
                            if (!CanImpact()) return;
                            SlantedRainArt(casterOrigin, Vector(dropAt), largeDropArt, FirestormDropSeconds, FirestormDropSeconds + .15,
                                slantCells: 28, clip: FirestormLargeDropClip, jitterRadians: .12);
                        });
                        Runtime.Schedule(fallAt + vaalDropQuanta, () =>
                        {
                            if (!CanImpact()) return;
                            ImpactAt(dropAt, vaalRadius, damageMore, large: true, emitExplosion: true);
                        });
                    }
                    return;
                }
                int baseDuration = ice
                    ? IcestormBaseDuration(Own(Stat.BaseSkillEffectDuration), Caster(Stat.Intelligence), Own(Stat.SkillEffectDurationPer100Int))
                    : Own(Stat.BaseSkillEffectDuration);
                double duration = SkillDurationModifiers.Seconds(baseDuration, Caster, Own,
                    ice ? DurationKinds(Player, gem.Effect) : SkillDurationModifiers.Kinds.None)
                    * (ice ? 1 : Math.Max(0, 1 + Caster(Stat.FirestormDurationPlusPct) / 100d));
                double interval = Own(Stat.FireStormFireballDelayMs) / 1000d * Math.Max(.01,
                    1 + (Own(Stat.FireStormFireballDelayPlusPct) + Caster(Stat.FireStormFireballDelayPlusPct)) / 100d);
                int limit = Own(Stat.FirestormMaxNumberOfStorms);
                if (duration <= 0 || interval <= 0 || limit <= 0) return;
                int spread = SkillRadius(Player, ice ? IcestormSpreadRadius : FirestormSpreadRadius, area, spell: true,
                    gem.Effect, playerStats);
                int firstRadius = (int)Math.Round(radius * SkillArea.RadiusMultiplier(Own(Stat.FirestormInitialImpactAreaOfEffectPlusPctFinal)));
                double firstDamage = Math.Max(0, 1 + Own(Stat.FirestormInitialImpactDamagePlusPctFinal) / 100d);
                var run = new FallingStormRun();
                var storms = ice ? icestorms : firestorms;
                while (storms.Count >= limit)
                {
                    storms[0].Replaced = true;
                    storms[0].RemoveArt?.Invoke();
                    storms.RemoveAt(0);
                }
                storms.Add(run);
                if (ice && GameServer.Core.Diagnostics.ServerTrace.Skills)
                    Console.WriteLine($"[icestorm] start at={aim} int={Caster(Stat.Intelligence)} seconds={duration:0.###} " +
                        $"interval={interval:0.###} radius={radius} spread={spread} active={storms.Count} totem={totem is not null}");
                long startNow = Runtime.Now;
                long end = startNow + ProjectileRuntime.Time(duration);
                long spacing = Math.Max(1, ProjectileRuntime.Time(interval));
                long dropQuanta = ProjectileRuntime.Time(FirestormDropSeconds);
                if (ice)
                    Effect(aim.X, aim.Y, IcestormStormArt, ProjectileRuntime.Time(duration), spread,
                        captureRemoval: remove => run.RemoveArt = remove);
                bool firstIsLarge = effect == "Firestorm";
                for (long due = startNow + spacing; due <= end; due += spacing)
                {
                    bool large = firstIsLarge;
                    firstIsLarge = false;
                    var dropAt = large ? aim : Impact();
                    int hitRadius = large ? firstRadius : radius;
                    double impactMore = damageMore * (large ? firstDamage : 1);
                    if (ice)
                    {
                        long iceDropStart = Math.Max(startNow, due - ProjectileRuntime.Time(.25));
                        double iceFall = Math.Max(.1, (due - iceDropStart) / (double)ProjectileRuntime.QuantaPerSecond);
                        Runtime.Schedule(iceDropStart, () =>
                        {
                            if (run.Replaced || !CanImpact()) return;
                            SlantedRainArt(casterOrigin, Vector(dropAt), IcestormStormArt, iceFall, iceFall + .15,
                                slantCells: 18 * (iceFall / .25), jitterRadians: .15);
                        });
                        Runtime.Schedule(due, () =>
                        {
                            if (run.Replaced || !CanImpact()) return;
                            ImpactAt(dropAt, hitRadius, impactMore, large: false, emitExplosion: true);
                        });
                        continue;
                    }
                    long dropStart = Math.Max(startNow, due - dropQuanta);
                    double actualFall = large ? FirestormDropSeconds
                        : Math.Max(.15, (due - dropStart) / (double)ProjectileRuntime.QuantaPerSecond);
                    double slant = (large ? 28 : 22) * Math.Min(1, actualFall / FirestormDropSeconds);
                    string dropArt = large ? largeDropArt : smallDropArt;
                    uint dropClip = large ? FirestormLargeDropClip : FirestormSmallDropClip;
                    Runtime.Schedule(dropStart, () =>
                    {
                        if (run.Replaced || !CanImpact()) return;
                        SlantedRainArt(casterOrigin, Vector(dropAt), dropArt, actualFall, actualFall + .15,
                            slantCells: slant, clip: dropClip, jitterRadians: large ? .10 : .15);
                    });
                    if (large && due < startNow + dropQuanta)
                    {
                        // Deal the initial hit on the skill's own cadence while syncing the giant meteor explosion to touchdown.
                        Runtime.Schedule(due, () =>
                        {
                            if (run.Replaced || !CanImpact()) return;
                            ImpactAt(dropAt, hitRadius, impactMore, large: true, emitExplosion: false);
                        });
                        Runtime.Schedule(startNow + dropQuanta, () =>
                        {
                            if (!CanImpact()) return;
                            EmitImpactExplosion(dropAt, hitRadius, large: true);
                        });
                    }
                    else
                    {
                        Runtime.Schedule(due, () =>
                        {
                            if (run.Replaced || !CanImpact()) return;
                            ImpactAt(dropAt, hitRadius, impactMore, large, emitExplosion: true);
                        });
                    }
                }
                Runtime.Schedule(end, () => storms.Remove(run));

                bool CanImpact() => Active && (allowDead || Player.PlayerLife > 0) && sacrifice.Current
                    && (placedHit is null && totem is null || current());
                void EmitImpactExplosion((int X, int Y) at, int hitRadius, bool large)
                {
                    if (ice)
                        Effect(at.X, at.Y, IcestormImpactArt, ProjectileRuntime.Time(.45), hitRadius);
                    else
                        Effect(at.X, at.Y, large ? impactArt : smallImpactArt,
                            ProjectileRuntime.Time(large ? 1.0 : .75), hitRadius,
                            startClip: large ? FirestormLargeImpactClip : FirestormSmallImpactClip);
                }
                void ImpactAt((int X, int Y) at, int hitRadius, double impactMore, bool large, bool emitExplosion)
                {
                    if (emitExplosion) EmitImpactExplosion(at, hitRadius, large);
                    if (chillStats is not null)
                        PlaceSkillChillingGroundLocked(Player, at, hitRadius, chilledGround, chillStats);
                    if (burningDps > 0 && burningGround > 0)
                        PlaceDamageGround(Vector(at), hitRadius, burningGround, DamageType.Fire, burningDps, Runtime.Now, artVariation);
                    if (placedHit is { } proxy)
                        proxy.Apply(Player, at, hitRadius, ProjectileWorldTime(Player), impactMore);
                    else if (totem is not null)
                        TotemNovaLocked(Player, this, totem, at, hitRadius, sequence, damageMore: impactMore, sharedCritical: critical);
                    else Enqueue(() => AreaSkillHitForUse(null, Player, gem.Id, gem, at, at, immediate: true, repeat: repeat,
                        damageMore: impactMore, radiusOverride: hitRadius, criticalRoll: critical, sacrifice: sacrifice,
                        triggeredCurrent: CanImpact, brandedTarget: brandedTarget, hitAndAilmentMore: beidatMore,
                        triggeredSpellSource: ice ? source : null));
                }

                (int X, int Y) Impact()
                {
                    var rng = AreaRng(Player);
                    double angle = rng.NextDouble() * Math.Tau;
                    double distance = Math.Sqrt(rng.NextDouble()) * spread;
                    return (aim.X + (int)Math.Round(Math.Cos(angle) * distance), aim.Y + (int)Math.Round(Math.Sin(angle) * distance));
                }
            });
        }
    }
}
