using NUnit.Framework;

namespace ZM.DebugerKit.Tests.Editor
{
    public class LogRedirectionTests
    {
        private const string PackageRoot = "Assets/ZMPackages/ZMDebuger";

        [Test]
        public void TryResolveBusinessFrame_SkipsDebugerLogApi_ForNormalColorWarningError()
        {
            string[] stackTraces =
            {
                // 普通日志
                "### 12:00:00-001 ThreadID 1: None Hello\n" +
                "UnityEngine.Debug:Log (object)\n" +
                "Debuger:Log (object) (at Assets/ZMPackages/ZMDebuger/Runtime/LogSystem/Debuger.LogApi.cs:29)\n" +
                "Game.LoginController:OnLoginSuccess () (at Assets/Scripts/Login/LoginController.cs:42)\n",

                // 彩色日志
                "<color=#00FFFF>### [铸梦] Cyan Hello</color>\n" +
                "UnityEngine.Debug:Log (object)\n" +
                "Debuger:ColorLog (ZM.DebugerKit.LogColor,object) (at Assets/ZMPackages/ZMDebuger/Runtime/LogSystem/Debuger.LogApi.cs:76)\n" +
                "Debuger:LogCyan (object) (at Assets/ZMPackages/ZMDebuger/Runtime/LogSystem/Debuger.LogApi.cs:98)\n" +
                "Game.BattleManager:StartBattle () (at Assets/Scripts/Battle/BattleManager.cs:88)\n",

                // 警告日志
                "### Warning\n" +
                "UnityEngine.Debug:LogWarning (object)\n" +
                "Debuger:LogWarning (string,object[]) (at Assets/ZMPackages/ZMDebuger/Runtime/LogSystem/Debuger.LogApi.cs:50)\n" +
                "Game.AssetLoader:Load () (at Assets/Scripts/Res/AssetLoader.cs:19)\n",

                // 错误日志
                "### Error\n" +
                "UnityEngine.Debug:LogError (object)\n" +
                "Debuger:LogError (object) (at Assets/ZMPackages/ZMDebuger/Runtime/LogSystem/Debuger.LogApi.cs:57)\n" +
                "Game.NetClient:Connect () (at Assets/Scripts/Net/NetClient.cs:123)\n",

                // ProtoBuffConvert.ToJson
                "### {}\n" +
                "UnityEngine.Debug:Log (object)\n" +
                "Debuger:Log (object) (at Assets/ZMPackages/ZMDebuger/Runtime/LogSystem/Debuger.LogApi.cs:29)\n" +
                "ZM.DebugerKit.ProtoBuffConvert:ToJson<LoginResp> (LoginResp) (at Assets/ZMPackages/ZMDebuger/Runtime/ToolKit/ProtoBuffConvert.cs:35)\n" +
                "Game.LoginHandler:Handle () (at Assets/Scripts/Net/LoginHandler.cs:77)\n"
            };

            (string expectedPath, int expectedLine)[] expected =
            {
                ("Assets/Scripts/Login/LoginController.cs", 42),
                ("Assets/Scripts/Battle/BattleManager.cs", 88),
                ("Assets/Scripts/Res/AssetLoader.cs", 19),
                ("Assets/Scripts/Net/NetClient.cs", 123),
                ("Assets/Scripts/Net/LoginHandler.cs", 77),
            };

            for (int i = 0; i < stackTraces.Length; i++)
            {
                bool ok = LogRedirection.TryResolveBusinessFrame(stackTraces[i], PackageRoot, out string path, out int line);
                Assert.IsTrue(ok, $"Case {i} should resolve.");
                Assert.AreEqual(expected[i].expectedPath, path, $"Case {i} path mismatch.");
                Assert.AreEqual(expected[i].expectedLine, line, $"Case {i} line mismatch.");
            }
        }

        [Test]
        public void TryResolveBusinessFrame_DoesNotSkipBusinessScriptWithSameFileName()
        {
            string stackTrace =
                "### Hello\n" +
                "UnityEngine.Debug:Log (object)\n" +
                "Debuger:Log (object) (at Assets/ZMPackages/ZMDebuger/Runtime/LogSystem/Debuger.LogApi.cs:29)\n" +
                "MyGame.Debuger:Run () (at Assets/Scripts/Debug/Debuger.cs:64)\n";

            bool ok = LogRedirection.TryResolveBusinessFrame(stackTrace, PackageRoot, out string path, out int line);
            Assert.IsTrue(ok);
            Assert.AreEqual("Assets/Scripts/Debug/Debuger.cs", path);
            Assert.AreEqual(64, line);
        }

        [Test]
        public void TryResolveBusinessFrame_NativeUnityDebugLog_ReturnsFalse()
        {
            string nativeStackTrace =
                "Normal Unity Log\n" +
                "UnityEngine.Debug:Log (object)\n" +
                "Game.Player:Start () (at Assets/Scripts/Player.cs:12)\n";

            bool ok = LogRedirection.TryResolveBusinessFrame(nativeStackTrace, PackageRoot, out string path, out int line);
            Assert.IsFalse(ok);
            Assert.IsNull(path);
            Assert.AreEqual(0, line);
        }

        [Test]
        public void TryResolveBusinessFrame_HandlesWindowsBackslashesInStackTrace()
        {
            string stackTrace =
                "### Hello\n" +
                "Debuger:Log (object) (at Assets\\ZMPackages\\ZMDebuger\\Runtime\\LogSystem\\Debuger.LogApi.cs:29)\n" +
                "Game.Launcher:Awake () (at Assets\\Game\\Launcher.cs:15)\n";

            bool ok = LogRedirection.TryResolveBusinessFrame(stackTrace, PackageRoot, out string path, out int line);
            Assert.IsTrue(ok);
            Assert.AreEqual("Assets/Game/Launcher.cs", path);
            Assert.AreEqual(15, line);
        }

        [Test]
        public void TryResolveBusinessFrame_SkipsLogEventHubDispatchAndLambdaFrames()
        {
            // 复现真实运行栈：EmitToUnityConsole -> Lambda -> LogEventHub.DispatchFrameworkLog:179 -> Debuger.EmitRawAfterFilter -> LogGreen -> 业务调用行
            string stackTrace =
                "<color=#00FF00>### 21:50:00-123 ThreadID 1: Green 资源加载完成</color>\n" +
                "UnityEngine.Debug:Log (object)\n" +
                "Debuger:EmitToUnityConsole (UnityEngine.LogType,string) (at Assets/ZMPackages/ZMDebuger/Runtime/LogSystem/Debuger.LogApi.cs:189)\n" +
                "Debuger/<>c__DisplayClass23_0:<EmitRawAfterFilter>b__0 () (at Assets/ZMPackages/ZMDebuger/Runtime/LogSystem/Debuger.LogApi.cs:159)\n" +
                "ZM.DebugerKit.LogEventHub:DispatchFrameworkLog (ZM.DebugerKit.LogLevel,UnityEngine.LogType,string,string,ZM.DebugerKit.LogColor,string,string,System.Action,ZM.DebugerKit.LogEventSource) (at Assets/ZMPackages/ZMDebuger/Runtime/LogSystem/LogEventHub.cs:179)\n" +
                "Debuger:EmitRawAfterFilter (ZM.DebugerKit.LogLevel,ZM.DebugerKit.LogColor,string,string) (at Assets/ZMPackages/ZMDebuger/Runtime/LogSystem/Debuger.LogApi.cs:150)\n" +
                "Debuger:EmitObjectAfterFilter (ZM.DebugerKit.LogLevel,ZM.DebugerKit.LogColor,string,object) (at Assets/ZMPackages/ZMDebuger/Runtime/LogSystem/Debuger.LogApi.cs:115)\n" +
                "Debuger:EmitObject (ZM.DebugerKit.LogLevel,ZM.DebugerKit.LogColor,string,object) (at Assets/ZMPackages/ZMDebuger/Runtime/LogSystem/Debuger.LogApi.cs:85)\n" +
                "Debuger:ColorLog (ZM.DebugerKit.LogColor,object) (at Assets/ZMPackages/ZMDebuger/Runtime/LogSystem/Debuger.LogApi.cs:50)\n" +
                "Debuger:LogGreen (object) (at Assets/ZMPackages/ZMDebuger/Runtime/LogSystem/Debuger.LogApi.cs:53)\n" +
                "ZM.DebugerKit.Samples.ZMDebugKitExperienceDemo:Awake () (at Assets/ZMPackages/ZMDebuger/Samples/Scripts/ZMDebugKitExperienceDemo.cs:50)\n";

            bool ok = LogRedirection.TryResolveBusinessFrame(stackTrace, PackageRoot, out string path, out int line);
            Assert.IsTrue(ok);
            Assert.AreEqual("Assets/ZMPackages/ZMDebuger/Samples/Scripts/ZMDebugKitExperienceDemo.cs", path);
            Assert.AreEqual(50, line);
        }

        [Test]
        public void TryResolveBusinessFrame_IgnoresFakeAtPatternInLogMessageBody()
        {
            string stackTrace =
                "### 加载失败 (at Assets/FakeMessagePath.cs:999)\n" +
                "UnityEngine.Debug:LogError (object)\n" +
                "Debuger:EmitToUnityConsole (UnityEngine.LogType,string) (at Assets/ZMPackages/ZMDebuger/Runtime/LogSystem/Debuger.LogApi.cs:189)\n" +
                "ZM.DebugerKit.LogEventHub:DispatchFrameworkLog (ZM.DebugerKit.LogLevel,UnityEngine.LogType,string,string,ZM.DebugerKit.LogColor,string,string,System.Action,ZM.DebugerKit.LogEventSource) (at Assets/ZMPackages/ZMDebuger/Runtime/LogSystem/LogEventHub.cs:179)\n" +
                "Game.RealLoader:LoadAsset () (at Assets/Scripts/RealLoader.cs:73)\n";

            bool ok = LogRedirection.TryResolveBusinessFrame(stackTrace, PackageRoot, out string path, out int line);
            Assert.IsTrue(ok);
            Assert.AreEqual("Assets/Scripts/RealLoader.cs", path);
            Assert.AreEqual(73, line);
        }

        [Test]
        public void TryResolveBusinessFrame_SupportsUpmEmbeddedAndPackageCachePaths()
        {
            const string upmRoot = "Packages/com.zm.debugkit";
            string embeddedStack =
                "### UPM Embedded\n" +
                "UnityEngine.Debug:Log (object)\n" +
                "Debuger:EmitToUnityConsoleInternal (UnityEngine.LogType,string) (at Packages/com.zm.debugkit/Runtime/LogSystem/Debuger.LogApi.cs:212)\n" +
                "ZM.DebugerKit.LogEventHub:DispatchFrameworkConsoleLog (ZM.DebugerKit.LogLevel,UnityEngine.LogType,string,string,ZM.DebugerKit.LogColor,string,string,ZM.DebugerKit.LogEventSource) (at Packages/com.zm.debugkit/Runtime/LogSystem/LogEventHub.cs:176)\n" +
                "Game.UpmCaller:Start () (at Assets/Scripts/UpmCaller.cs:31)\n";

            Assert.IsTrue(LogRedirection.TryResolveBusinessFrame(embeddedStack, upmRoot, out string p1, out int l1));
            Assert.AreEqual("Assets/Scripts/UpmCaller.cs", p1);
            Assert.AreEqual(31, l1);

            string cacheStack =
                "### UPM PackageCache\n" +
                "UnityEngine.Debug:Log (object)\n" +
                "Debuger:EmitToUnityConsoleInternal (UnityEngine.LogType,string) (at ./Library/PackageCache/com.zm.debugkit@f86dc98/Runtime/LogSystem/Debuger.LogApi.cs:212)\n" +
                "Game.UpmCacheCaller:Awake () (at Assets/Scripts/UpmCacheCaller.cs:18)\n";

            Assert.IsTrue(LogRedirection.TryResolveBusinessFrame(cacheStack, upmRoot, out string p2, out int l2));
            Assert.AreEqual("Assets/Scripts/UpmCacheCaller.cs", p2);
            Assert.AreEqual(18, l2);
        }
    }
}
