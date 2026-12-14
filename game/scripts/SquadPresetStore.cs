using Godot;
using PJ1.Core;
using FileAccess = Godot.FileAccess;

namespace PJ1.Game;

/// <summary>
/// 부대 프리셋 파일 (user://squad_presets.json). 없거나 읽을 수 없으면 기본 프리셋을 쓴다.
/// 자동 테스트는 사용자 파일을 읽거나 쓰지 않는다 (항상 기본 프리셋, 결과가 실행마다 같게).
/// </summary>
public static class SquadPresetStore
{
    private const string Path = "user://squad_presets.json";

    public static SquadPresetLibrary Load()
    {
        if (AutoTest.Requested || !FileAccess.FileExists(Path)) return SquadPresetLibrary.CreateDefault();
        try
        {
            var lib = SquadPresetLibrary.FromJson(FileAccess.GetFileAsString(Path));
            return lib.Presets.Count > 0 ? lib : SquadPresetLibrary.CreateDefault();
        }
        catch (Exception e)
        {
            GD.PushWarning($"[부대] 프리셋 파일을 읽지 못해 기본 프리셋을 씀: {e.Message}");
            return SquadPresetLibrary.CreateDefault();
        }
    }

    public static void Save(SquadPresetLibrary library)
    {
        if (AutoTest.Requested) return;
        using var file = FileAccess.Open(Path, FileAccess.ModeFlags.Write);
        if (file is null)
        {
            GD.PushWarning($"[부대] 프리셋 파일을 저장하지 못함: {FileAccess.GetOpenError()}");
            return;
        }
        file.StoreString(library.ToJson());
    }
}
