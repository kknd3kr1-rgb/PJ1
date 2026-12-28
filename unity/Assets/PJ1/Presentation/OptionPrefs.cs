using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace PJ1.Presentation
{
    /// <summary>
    /// 옵션 설정(소리·그래픽·창 크기·키)을 적는 PlayerPrefs 이름 모음과, 게임 이름이 바뀌었을 때 한 번만 옮기는 처리 (스팀 출시 준비 2026-12-26).
    /// 윈도우에서 PlayerPrefs 는 레지스트리의 회사·제품 이름 아래에 있어, 출시 이름으로 바꾸면 모두 기본값으로 돌아간다.
    /// 저장 파일은 <see cref="SaveFolder"/> 가 옮긴다. 옛 값은 읽기만 하고 지우지 않으며, 새 자리에 있는 값은 덮어쓰지 않는다.
    /// 회사·제품 이름이 그대로면 아무 일도 하지 않고, 실패해도 게임은 그대로 시작한다.
    /// </summary>
    public static class OptionPrefs
    {
        public const string Quality = "pj1.quality", Shadows = "pj1.shadows", Silhouettes = "pj1.silhouettes";
        public const string SafeColors = "pj1.safe_colors", TextSize = "pj1.text_size";
        public const string CameraPan = "pj1.camera.pan", CameraRotate = "pj1.camera.rotate", CameraZoom = "pj1.camera.zoom", EdgeScroll = "pj1.camera.edge";
        public const string WindowWidth = "pj1.window_w", WindowHeight = "pj1.window_h";
        public const string SoundMaster = "pj1.sound.master", SoundEffects = "pj1.sound.effects", SoundMusic = "pj1.sound.music";
        public const string Keys = "pj1.keys", Language = "pj1.language";
        public const string MissionsDone = "pj1.missions_done";

        /// <summary>옮기기를 끝냈다는 표시. 있으면 다시 옮기지 않는다.</summary>
        public const string MovedMark = "pj1.moved_from_old_name";

        /// <summary>옮길 이름과 값의 종류. 새 옵션을 만들면 위에 이름을 적고 여기에도 넣는다 (빠뜨리면 OptionPrefsTests 가 알려 준다).</summary>
        public static readonly IReadOnlyList<(string Name, Type Type)> All = new[]
        {
            (Quality, typeof(int)), (Shadows, typeof(int)), (Silhouettes, typeof(int)),
            (SafeColors, typeof(int)), (TextSize, typeof(int)),
            (CameraPan, typeof(float)), (CameraRotate, typeof(float)), (CameraZoom, typeof(float)), (EdgeScroll, typeof(int)),
            (WindowWidth, typeof(int)), (WindowHeight, typeof(int)),
            (SoundMaster, typeof(float)), (SoundEffects, typeof(float)), (SoundMusic, typeof(float)),
            (Keys, typeof(string)), (Language, typeof(int)), (MissionsDone, typeof(int)),
        };

        /// <summary>창 모드·화면 크기는 유니티가 스스로 적는 값이라, 옛 값을 읽어 첫 실행에 한 번 화면에 넣는다.</summary>
        const string UnityMode = "Screenmanager Fullscreen mode", UnityNative = "Screenmanager Resolution Use Native",
            UnityWidth = "Screenmanager Resolution Width", UnityHeight = "Screenmanager Resolution Height";

        static (bool Windowed, Vector2Int Size)? _oldScreen;

        /// <summary>회사·제품 이름이 바뀌었는지.</summary>
        public static bool Renamed(string company, string product)
            => !string.Equals(company, SaveFolder.OldCompany, StringComparison.OrdinalIgnoreCase)
               || !string.Equals(product, SaveFolder.OldProduct, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// 새 자리에 없고 옛 자리에 있는 값만 넣고, 넣은 수를 돌려준다. readOld 는 없는 값이면 null.
        /// 하나라도 못 읽으면 나머지를 마저 옮긴 뒤 예외를 던진다 (부르는 쪽이 표시를 남기지 않아 다음 실행 때 다시 해 본다).
        /// </summary>
        public static int CopyMissing(Func<string, Type, object> readOld, Func<string, bool> has, Action<string, object> put)
        {
            int copied = 0;
            Exception failed = null;
            foreach (var (name, type) in All)
            {
                if (has(name)) continue;
                try
                {
                    var value = readOld(name, type);
                    if (value == null) continue;
                    put(name, value);
                    copied++;
                }
                catch (Exception e) { failed ??= e; }
            }
            if (failed != null) throw new IOException($"{copied}개는 옮겼지만 일부 실패: {failed.Message}", failed);
            return copied;
        }

        /// <summary>옛 창 모드·화면 크기. 전에 바꾼 적이 없거나(화면 크기 그대로인 전체 화면) 값이 이상하면 null.</summary>
        public static (bool Windowed, Vector2Int Size)? OldScreen(Func<string, Type, object> readOld)
        {
            if (!(readOld(UnityMode, typeof(int)) is int mode && readOld(UnityWidth, typeof(int)) is int w && readOld(UnityHeight, typeof(int)) is int h)) return null;
            bool windowed = mode == (int)FullScreenMode.Windowed;
            if (w < 320 || h < 240 || (!windowed && !(readOld(UnityNative, typeof(int)) is int native && native == 0))) return null;
            return (windowed, new Vector2Int(w, h));
        }

        /// <summary>유니티가 레지스트리에 적는 값 이름: 이름 뒤에 _h 와 글자들로 만든 수를 붙인다.</summary>
        public static string RegistryName(string name)
        {
            uint hash = 5381;
            foreach (byte b in Encoding.UTF8.GetBytes(name)) hash = unchecked(hash * 33) ^ b;
            return $"{name}_h{hash}";
        }

        /// <summary>레지스트리 값을 원래 값으로: 정수 = 4바이트, 소수 = 8바이트(double), 글 = UTF-8 끝에 0. 종류가 다르면 null.</summary>
        public static object Decode(byte[] data, Type type)
        {
            if (data == null) return null;
            if (type == typeof(int)) return data.Length == 4 ? BitConverter.ToInt32(data, 0) : (object)null;
            if (type == typeof(float)) return data.Length == 8 ? (float)BitConverter.ToDouble(data, 0) : (object)null;
            int length = data.Length;
            while (length > 0 && data[length - 1] == 0) length--;
            return Encoding.UTF8.GetString(data, 0, length);
        }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        /// <summary>레지스트리 HKEY_CURRENT_USER 의 folder 에서 PlayerPrefs 값 하나를 읽는다 (읽기만). 없으면 null.</summary>
        public static object ReadRegistry(string folder, string name, Type type)
        {
            const uint any = 0xffff;
            var user = new IntPtr(unchecked((int)0x80000001));   // HKEY_CURRENT_USER
            string value = RegistryName(name);
            int size = 0;
            int result = RegGetValueW(user, folder, value, any, IntPtr.Zero, null, ref size);
            if (result == 2 || result == 3) return null;   // 그런 자리나 값이 없음
            var data = new byte[size];
            if (result == 0 && size > 0) result = RegGetValueW(user, folder, value, any, IntPtr.Zero, data, ref size);
            if (result != 0) throw new IOException($"레지스트리 읽기 오류 {result} ({name})");
            Array.Resize(ref data, size);
            return Decode(data, type);
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int RegGetValueW(IntPtr key, string folder, string value, uint flags, IntPtr type, byte[] data, ref int size);

        /// <summary>옵션 값을 처음 읽기 전에 (옵션들은 화면을 차릴 때 처음 읽는다).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void MoveOnStart()
        {
            _oldScreen = null;
            if (Application.isEditor || !Renamed(Application.companyName, Application.productName)) return;   // 편집기는 다른 자리에 적는다
            try
            {
                if (PlayerPrefs.HasKey(MovedMark)) return;
                string folder = $@"Software\{SaveFolder.OldCompany}\{SaveFolder.OldProduct}";
                object ReadOld(string name, Type type) => ReadRegistry(folder, name, type);
                int copied = CopyMissing(ReadOld, PlayerPrefs.HasKey, Put);
                _oldScreen = OldScreen(ReadOld);
                PlayerPrefs.SetInt(MovedMark, 1);
                PlayerPrefs.Save();
                if (copied > 0) Debug.Log($"[설정] 옛 이름에서 옵션 {copied}개를 가져옴");
            }
            catch (Exception e) { Debug.LogWarning($"[설정] 옛 옵션을 다 가져오지 못함 (다음 실행 때 다시 해 봄): {e.Message}"); }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void RestoreScreen()
        {
            if (!(_oldScreen is (bool windowed, Vector2Int size)) || Application.isBatchMode) return;
            _oldScreen = null;
            try { ScreenOptions.Restore(windowed, size); }
            catch (Exception e) { Debug.LogWarning($"[설정] 옛 화면 크기로 바꾸지 못함: {e.Message}"); }
        }
#endif

        static void Put(string name, object value)
        {
            if (value is int i) PlayerPrefs.SetInt(name, i);
            else if (value is float f) PlayerPrefs.SetFloat(name, f);
            else PlayerPrefs.SetString(name, (string)value);
        }
    }
}
