using System.IO;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

// 빌드가 끝나면 Retry.exe 옆에 server.txt(로비 서버 IP)를 만든다.
// 어떤 방법으로 빌드하든 실행된다. 이미 있으면 적어 둔 IP를 지키려고 건드리지 않는다.
public sealed class ServerAddressFile : IPostprocessBuildWithReport
{
    public int callbackOrder => 0;

    public void OnPostprocessBuild(BuildReport report)
    {
        string dir = Path.GetDirectoryName(report.summary.outputPath);
        if (string.IsNullOrEmpty(dir)) return;
        string path = Path.Combine(dir, "server.txt");
        if (!File.Exists(path)) File.WriteAllText(path, "127.0.0.1");   // 같은 PC 기본값. 다른 PC면 그 IP로 바꾼다
    }
}
