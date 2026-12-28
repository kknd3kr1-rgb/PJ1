using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using PJ1.Simulation;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 플레이어가 고른 병종 스킨 저장·불러오기 (<see cref="SaveFolder.Player"/>/unit_skins.json).
    /// 값은 이름(문자열)으로 저장해 enum 순서가 바뀌어도 깨지지 않고, 없어진 값은 그 부위의 기본값이 된다.
    /// 게임에서는 내 팀이 고른 스킨을, AI 팀은 고를 수 있는 범위 안에서 시드로 정한 무작위 조합을 쓴다.
    /// </summary>
    public static class SkinSettings
    {
        public static string FilePath => Path.Combine(SaveFolder.Player, "unit_skins.json");

        private static UnitSkin[] _player;

        /// <summary>내 스킨 (병종 번호 순). 처음 읽을 때 파일에서 불러온다.</summary>
        public static UnitSkin[] Player => _player ??= Load();

        public static UnitSkin[] Defaults()
        {
            var s = new UnitSkin[UnitCatalog.All.Count];
            for (int i = 0; i < s.Length; i++) s[i] = UnitSkinCatalog.ByType[i].Default;
            return s;
        }

        public static UnitSkin[] Load()
        {
            try
            {
                if (File.Exists(FilePath)) return FromJson(File.ReadAllText(FilePath));
            }
            catch (Exception e) { Debug.LogWarning($"[스킨] 불러오기 실패, 기본값 사용: {e.Message}"); }
            return Defaults();
        }

        public static void Save()
        {
            try { SaveFiles.WriteSafely(FilePath, Encoding.UTF8.GetBytes(ToJson(Player))); }
            catch (Exception e) { Debug.LogWarning($"[스킨] 저장 실패: {e.Message}"); }
        }

        /// <summary>팀별 스킨: 플레이어 팀은 저장값, 나머지 팀은 시드로 정한 무작위 조합.</summary>
        public static UnitSkin[][] ForTeams(int teams, int playerTeam, uint seed)
        {
            var result = new UnitSkin[teams][];
            for (int t = 0; t < teams; t++)
            {
                if (t == playerTeam) { result[t] = (UnitSkin[])Player.Clone(); continue; }
                var rng = new Unity.Mathematics.Random(seed * 7919u + (uint)t * 104729u + 1u);
                result[t] = new UnitSkin[UnitCatalog.All.Count];
                for (int i = 0; i < result[t].Length; i++) result[t][i] = RandomSkin(UnitSkinCatalog.ByType[i], ref rng);
            }
            return result;
        }

        public static UnitSkin RandomSkin(UnitSkinOptions o, ref Unity.Mathematics.Random rng) => new()
        {
            Head = o.Heads[rng.NextInt(o.Heads.Length)],
            Top = o.Tops[rng.NextInt(o.Tops.Length)],
            Bottom = o.Bottoms[rng.NextInt(o.Bottoms.Length)],
            Weapon = o.Weapons[rng.NextInt(o.Weapons.Length)],
            Shield = o.Shields[rng.NextInt(o.Shields.Length)],
            Mount = o.Mounts[rng.NextInt(o.Mounts.Length)],
        };

        // ── JSON ────────────────────────────────────────

        [Serializable] private sealed class Entry { public string Type, Head, Top, Bottom, Weapon, Shield, Mount; }
        [Serializable] private sealed class FileData { public List<Entry> Units = new(); }

        public static string ToJson(UnitSkin[] skins)
        {
            var data = new FileData();
            for (int i = 0; i < skins.Length && i < UnitCatalog.All.Count; i++)
            {
                var s = skins[i];
                data.Units.Add(new Entry
                {
                    Type = UnitCatalog.All[i].Key, Head = s.Head.ToString(), Top = s.Top.ToString(), Bottom = s.Bottom.ToString(),
                    Weapon = s.Weapon.ToString(), Shield = s.Shield.ToString(), Mount = s.Mount.ToString(),
                });
            }
            return JsonUtility.ToJson(data, true);
        }

        /// <summary>JSON 을 읽는다. 없는 병종·모르는 값·고를 수 없는 값은 기본값으로 채운다.</summary>
        public static UnitSkin[] FromJson(string json)
        {
            var skins = Defaults();
            var data = JsonUtility.FromJson<FileData>(json);
            if (data?.Units == null) return skins;
            foreach (var e in data.Units)
            {
                int id = -1;
                for (int i = 0; i < UnitCatalog.All.Count; i++) if (UnitCatalog.All[i].Key == e.Type) id = i;
                if (id < 0) continue;
                var s = skins[id];
                s.Head = Parse(e.Head, s.Head);
                s.Top = Parse(e.Top, s.Top);
                s.Bottom = Parse(e.Bottom, s.Bottom);
                s.Weapon = Parse(e.Weapon, s.Weapon);
                s.Shield = Parse(e.Shield, s.Shield);
                s.Mount = Parse(e.Mount, s.Mount);
                skins[id] = UnitSkinCatalog.ByType[id].Sanitize(s);
            }
            return skins;
        }

        private static T Parse<T>(string text, T fallback) where T : struct, Enum =>
            text != null && Enum.TryParse(text, out T v) && Enum.IsDefined(typeof(T), v) ? v : fallback;
    }
}
