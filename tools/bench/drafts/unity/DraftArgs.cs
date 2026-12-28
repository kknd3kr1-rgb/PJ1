namespace PJ1.Simulation
{
    /// <summary>묶어 돌리기 복사본에만 넣는 파일: 촬영 도구가 읽는 명령줄 인자를 장면마다 바꿔 준다. 묶어 돌리는 중이 아니면 원래 명령줄.</summary>
    public static class DraftArgs
    {
        public const string Key = "PJ1.DraftBatch.Args";

        public static string[] Get()
        {
            var own = System.Environment.GetCommandLineArgs();
#if UNITY_EDITOR
            try
            {
                string more = UnityEditor.SessionState.GetString(Key, "");
                if (more.Length > 0) return System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Concat(own, more.Split('\n')));
            }
            catch (UnityEngine.UnityException) { }   // 메인 스레드가 아닐 때
#endif
            return own;
        }
    }
}
