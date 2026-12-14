using System.Linq;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEngine;

namespace PJ1.EditorTools
{
    /// <summary>
    /// 명령줄에서 패키지를 넣고 빼는 도구. 버전을 적지 않으면 이 에디터에 맞는 버전을 Package Manager 가 고른다.
    /// 실행: unity run . -- -executeMethod PJ1.EditorTools.PackageSetup.Run
    /// </summary>
    public static class PackageSetup
    {
        static readonly string[] Add =
        {
            "com.unity.entities",
            "com.unity.entities.graphics",
            "com.unity.burst",
            "com.unity.collections",
            "com.unity.mathematics",
        };

        static readonly string[] Remove =
        {
            "com.unity.visualscripting",
            "com.unity.collab-proxy",
            "com.unity.multiplayer.center",
        };

        static AddAndRemoveRequest _request;

        public static void Run()
        {
            _request = Client.AddAndRemove(Add, Remove);
            EditorApplication.update += Poll;
        }

        static void Poll()
        {
            if (!_request.IsCompleted) return;
            EditorApplication.update -= Poll;
            if (_request.Status == StatusCode.Success)
            {
                foreach (var p in _request.Result.Where(p => Add.Contains(p.name)))
                    Debug.Log($"[PackageSetup] {p.name} {p.version}");
                Debug.Log("[PackageSetup] 성공");
                EditorApplication.Exit(0);
            }
            else
            {
                Debug.LogError($"[PackageSetup] 실패: {_request.Error?.message}");
                EditorApplication.Exit(1);
            }
        }
    }
}
