using System.Collections.Generic;
using Unity.Entities;

namespace PJ1.Simulation
{
    // 부대·정찰대 목록의 저장

    public sealed partial class SquadRoster
    {
        internal void SaveState(SaveWriter w)
        {
            w.Byte(Team);
            w.Int(_squads.Length);
            w.Byte((byte)ArmyFormation);
            foreach (var s in _squads)
            {
                w.List(s.Members, w.Ref);
                w.Map(s.KeyCounts, w.Text, w.Int);
                w.Bool(s.Preset != null);
                if (s.Preset != null)
                {
                    w.Text(s.Preset.Name);
                    w.List(s.Preset.Slots, x =>
                    {
                        w.Text(x.UnitKey);
                        w.Int(x.Count);
                    });
                }
                w.Float(s.Food);
                w.Bool(s.Starving);
                w.Float(s.StarvingSeconds);
                w.Byte(s.StarvationStage);
                w.Bool(s.Front.HasValue);
                if (s.Front.HasValue) w.Float2(s.Front.Value);
                w.Byte((byte)s.Formation);
                w.Int(s.Kills);
                w.Int(s.Veterancy);
                w.Int(s.RetreatReadyTick);
                w.Int(s.PeakCount);
                w.Bool(s.BeyondSupply);
                w.List(s.SupplyWaypoints, w.Float2);
                w.Int(s.CartsOut);
                w.Int(s.CartReadyTick);
            }
            w.Map(_squadOf, w.Ref, w.Int);
            w.Map(_keyOf, w.Ref, w.Text);
        }

        internal static SquadRoster LoadFrom(Battlefield field, SaveReader r)
        {
            var roster = new SquadRoster(field, r.Byte(), r.Int()) { ArmyFormation = (FormationKind)r.Byte() };
            foreach (var s in roster._squads)
            {
                s.Members.AddRange(r.List(r.Ref));
                r.Map(s.KeyCounts, r.Text, r.Int);
                if (r.Bool()) s.Preset = new SquadPreset(r.Text(), r.List(() => new SquadSlot(r.Text(), r.Int())));
                s.Food = r.Float();
                s.Starving = r.Bool();
                s.StarvingSeconds = r.Float();
                s.StarvationStage = r.Byte();
                if (r.Bool()) s.Front = r.Float2();
                s.Formation = (FormationKind)r.Byte();
                s.Kills = r.Int();
                s.Veterancy = r.Int();
                s.RetreatReadyTick = r.Int();
                s.PeakCount = r.Int();
                s.BeyondSupply = r.Bool();
                s.SupplyWaypoints.AddRange(r.List(r.Float2));
                s.CartsOut = r.Int();
                s.CartReadyTick = r.Int();
            }
            r.Map(roster._squadOf, r.Ref, r.Int);
            r.Map(roster._keyOf, r.Ref, r.Text);
            return roster;
        }
    }

    public sealed partial class ScoutRoster
    {
        internal void SaveState(SaveWriter w)
        {
            w.Byte(Team);
            w.Int(TrainingLevel);
            foreach (var t in _teams)
            {
                w.Bool(t != null);
                if (t == null) continue;
                w.Int(t.TypeId);
                w.List(t.Members, w.Ref);
            }
            w.Map(_teamOf, w.Ref, w.Int);
        }

        internal static ScoutRoster LoadFrom(Battlefield field, SaveReader r)
        {
            var roster = new ScoutRoster(field, r.Byte()) { TrainingLevel = r.Int() };
            for (int i = 0; i < roster._teams.Length; i++)
            {
                if (!r.Bool()) continue;
                var team = roster._teams[i] = new ScoutTeam(i, r.Int());
                team.Members.AddRange(r.List(r.Ref));
            }
            r.Map(roster._teamOf, r.Ref, r.Int);
            return roster;
        }
    }
}
