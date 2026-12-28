using System;
using System.IO;
using System.Text;
using PJ1.Simulation;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>플레이어가 정한 부대별 프리셋 저장·불러오기 (<see cref="SaveFolder.Player"/>/squad_presets.json).</summary>
    public static class SquadPresetSettings
    {
        public static string FilePath => Path.Combine(SaveFolder.Player, "squad_presets.json");

        private static SquadPreset[] _player;

        /// <summary>부대 번호 순 프리셋 (null = 없음). 처음 읽을 때 파일에서 불러온다.</summary>
        public static SquadPreset[] Player => _player ??= Load();

        private static SquadPreset[] Load()
        {
            try
            {
                if (File.Exists(FilePath)) return SquadPresetPlan.FromJson(File.ReadAllText(FilePath));
            }
            catch (Exception e) { Debug.LogWarning($"[프리셋] 불러오기 실패, 빈 값 사용: {e.Message}"); }
            return SquadPresetPlan.Empty();
        }

        public static void Save()
        {
            try { SaveFiles.WriteSafely(FilePath, Encoding.UTF8.GetBytes(SquadPresetPlan.ToJson(Player))); }
            catch (Exception e) { Debug.LogWarning($"[프리셋] 저장 실패: {e.Message}"); }
        }
    }
}
