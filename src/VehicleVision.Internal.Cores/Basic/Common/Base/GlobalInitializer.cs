// Modifications Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// Modified for VehicleVision.Internal.FileCenter. See NOTICE for attribution.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Buffers;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.Serialization;

using VehicleVision.Internal.Cores.Basic;
using VehicleVision.Internal.Cores.Helper.Basic;
using static VehicleVision.Internal.Cores.Globals.Basic;

namespace VehicleVision.Internal.Cores.Basic;

public static partial class CoresConfig
{
    public static partial class CoresLibConfig
    {
        public static readonly Copenhagen<CoresCaps> Caps = CoresCaps.None;
    }
}

public class CoresLibraryShutdowningException : ApplicationException { }

public class CoresLibraryResult
{
    public LeakCheckerResult LeakCheckerResult { get; }

    public CoresLibraryResult(LeakCheckerResult leakCheckerResult)
    {
        this.LeakCheckerResult = leakCheckerResult;
    }
}

[Flags]
public enum CoresMode
{
    Application = 0,
    Daemon,
    Library,
}

[Flags]
public enum CoresCaps : long
{
    None = 0,
    BlazorApp = 1,
}

public class CoresLibOptions : ICloneable
{
    public DebugMode DebugMode { get; private set; }
    public bool PrintStatToConsole { get; private set; }
    public bool RecordLeakFullStack { get; private set; }
    public bool NohupMode { get; private set; }
    public bool NoTelnetMode { get; private set; }
    public bool ShowVersion { get; private set; }
    public CoresMode Mode { get; private set; }
    public string AppName { get; }
    public string SmtpServer { get; private set; } = "";
    public bool SmtpUseSsl { get; private set; } = false;
    public string SmtpUsername { get; private set; } = "";
    public string SmtpPassword { get; private set; } = "";
    public string SmtpFrom { get; private set; } = "";
    public string SmtpTo { get; private set; } = "";
    public string SelfUpdateTimestampUrl { get; private set; } = "";
    public string SelfUpdateExeUrl { get; private set; } = "";
    public string SelfUpdateSslHash { get; private set; } = "";
    public bool SelfUpdateInternalCopyMode { get; private set; } = false;
    public string SelfUpdateInternalCopyModeToken { get; private set; } = "";
    public bool NoMoreUpdateMode { get; private set; } = false;
    public int SmtpMaxLines { get; private set; } = SmtpLogRouteSettings.DefaultMaxLines;
    public LogPriority SmtpLogLevel { get; private set; } = LogPriority.Debug;

    public CoresLibOptions(CoresMode mode, string appName, DebugMode defaultDebugMode = DebugMode.Debug, bool defaultPrintStatToConsole = false, bool defaultRecordLeakFullStack = false)
    {
        this.DebugMode = defaultDebugMode;
        this.PrintStatToConsole = defaultPrintStatToConsole;
        this.RecordLeakFullStack = defaultRecordLeakFullStack;

        this.Mode = mode;
        this.AppName = appName._NonNullTrim();

        if (this.AppName._IsEmpty()) throw new ArgumentNullException("AppName");
    }

    public void InternalSetMode(EnsureInternal yes, CoresMode mode)
    {
        this.Mode = mode;
    }

    public string[] OverrideOptionsByArgs(string[] args)
    {
        List<string> newArgsList = new List<string>();

        var procs = new List<(string OptionName, bool consumeNext, Action<string, string> Callback)>();

        // Options definitions
        procs.Add(("debugmode", true, (name, next) => { this.DebugMode = next._ParseEnum(DebugMode.Debug, true, true); }));
        procs.Add(("printstat", false, (name, next) => { this.PrintStatToConsole = true; }));
        procs.Add(("fullleak", false, (name, next) => { this.RecordLeakFullStack = true; }));
        procs.Add(("nohup", false, (name, next) => { this.NohupMode = true; }));
        procs.Add(("notelnet", false, (name, next) => { this.NoTelnetMode = true; }));
        procs.Add(("version", false, (name, next) => { this.ShowVersion = true; }));
        procs.Add(("smtpserver", true, (name, next) => { this.SmtpServer = next; }));
        procs.Add(("smtpusessl", false, (name, next) => { this.SmtpUseSsl = true; }));
        procs.Add(("smtpusername", true, (name, next) => { this.SmtpUsername = next; }));
        procs.Add(("smtppassword", true, (name, next) => { this.SmtpPassword = next; }));
        procs.Add(("smtpfrom", true, (name, next) => { this.SmtpFrom = next; }));
        procs.Add(("smtpto", true, (name, next) => { this.SmtpTo = next; }));
        procs.Add(("smtpmaxlines", true, (name, next) => { this.SmtpMaxLines = next._ToInt(); }));
        procs.Add(("smtploglevel", true, (name, next) => { this.SmtpLogLevel = LogPriority.Debug.ParseAsDefault(next, true); }));
        procs.Add(("selfupdatetimestampurl", true, (name, next) => { this.SelfUpdateTimestampUrl = next; }));
        procs.Add(("selfupdateexeurl", true, (name, next) => { this.SelfUpdateExeUrl = next; }));
        procs.Add(("selfupdatesslhash", true, (name, next) => { this.SelfUpdateSslHash = next; }));
        procs.Add(("selfupdateinternalcopymode", true, (name, next) => { this.SelfUpdateInternalCopyMode = true; SelfUpdateInternalCopyModeToken = next; }));
        procs.Add(("nomoreupdatemode", false, (name, next) => { this.NoMoreUpdateMode = true; }));

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i]._NonNullTrim();

            bool consumed = false;

            if (arg._TryTrimStartWith(out string arg2, StringComparison.OrdinalIgnoreCase, "--", "-", "/"))
            {
                var proc = procs.Where(x => x.OptionName._IsSamei(arg2)).FirstOrDefault();
                if (proc != default)
                {
                    string nextArg = "";
                    if (proc.consumeNext)
                    {
                        nextArg = args[i + 1];
                        i++;
                    }

                    consumed = true;

                    proc.Callback(arg, nextArg);
                }
            }

            if (consumed == false)
            {
                newArgsList.Add(args[i]);
            }
        }

        return newArgsList.ToArray();
    }

    public object Clone() => this.MemberwiseClone();
}

public static class CoresLib
{
    static Once SetDebugModeOnce;

    public static bool Inited { get; private set; } = false;
    static readonly CriticalSection InitLockObj = new CriticalSection();

    public static IReadOnlyList<string> Args { get; private set; } = null!;
    public static CoresLibOptions Options { get; private set; } = null!;
    public static CoresCaps Caps => CoresConfig.CoresLibConfig.Caps;

    public static string AppName { get; private set; } = null!;
    public static string AppNameFnSafe { get; private set; } = null!;

    public static string Report_CommandName { get; set; } = "";
    public static string Report_SimpleResult { get; set; } = "";
    public static bool Report_HasError { get; set; } = false;

    static CoresMode mode;
    public static CoresMode Mode
    {
        get
        {
            CheckInited();
            return mode;
        }
        private set => mode = value;
    }

    public static string LogFileSuffix { get; private set; } = "";

    public static readonly string CoresLibSourceCodeFileName = Dbg.GetCallerSourceCodeFilePath();

    public static string[] Init(CoresLibOptions options, params string[] args)
    {
        UnixConsoleSpecialUtil.DisableDotNetConsoleModeChange();

        lock (InitLockObj)
        {
            if (Inited)
            {
                throw new ApplicationException("CoresLib is already inited.");
            }

            options = (CoresLibOptions)options.Clone();

            CoresLib.Report_CommandName = "";
            CoresLib.Report_SimpleResult = "";
            CoresLib.Report_HasError = false;

            CoresLib.AppName = options.AppName;
            CoresLib.AppNameFnSafe = PathParser.Windows.MakeSafeFileName(CoresLib.AppName);
            CoresLib.Mode = options.Mode;
            CoresLib.LogFileSuffix = "";

#if CORES_BASIC_DAEMON
            // Daemon モードの場合は LogFileSuffix を決定するためにスタートアップ引数を先読みして動作モードを決定する
            bool isDaemonExecMode = false;

            foreach (string arg in args)
            {
                DaemonCmdType type = arg._ParseEnum(DaemonCmdType.Unknown);
                if (type.EqualsAny(DaemonCmdType.ExecMain, DaemonCmdType.Test, DaemonCmdType.TestDebug, DaemonCmdType.TestWeb, DaemonCmdType.WinExecSvc))
                {
                    if (CoresLib.mode == CoresMode.Daemon || args.Where(x => x._InStr("daemon", true)).Any())
                    {
                        // 明示的に CoresLib.Mode == Daemon と指定された場合か、
                        // またはコマンドライン引数によって Daemon である旨が指定された場合
                        isDaemonExecMode = true;
                        break;
                    }
                }
            }

            if (isDaemonExecMode)
            {
                // Daemon のメイン処理を実行するモードのようであるから LogFileSuffix にそのことがわかる文字列を設定する
                CoresLib.LogFileSuffix = Consts.Strings.DaemonExecModeLogFileSuffix;

                CoresLib.Mode = CoresMode.Daemon;

                options.InternalSetMode(EnsureInternal.Yes, CoresMode.Daemon);
            }
#endif

            string[] newArgs = options.OverrideOptionsByArgs(args);

            if (options.ShowVersion)
            {
                // Show version
                Console.WriteLine($"{options.AppName} {options.Mode}");
                Console.WriteLine();

                var vals = Env.GetCoresEnvValuesList();

                foreach (var kv in vals)
                {
                    Console.WriteLine($"  {kv.Key}: {kv.Value}");
                }

                Console.WriteLine();

                Environment.Exit(0);
            }

            if (SetDebugModeOnce.IsFirstCall())
            {
                Dbg.SetDebugMode(options.DebugMode, options.PrintStatToConsole, options.RecordLeakFullStack);
            }

            Inited = true;

            try
            {
                InitModules(options);
            }
            catch
            {
                Inited = false;
                throw;
            }

            CoresLib.Args = newArgs.ToList();

            Env._SetCommandLineInternal(Str.BuildCmdLine(CoresLib.Args));

            CoresLib.Options = options;

            RunAllEssentialLibraryHealthCheckTestIfNeeded(options);

            return newArgs;
        }
    }

    // Release ビルドの場合のみ、新しいバイナリの初回起動時にライブラリ動作テストを実施する
    static void RunAllEssentialLibraryHealthCheckTestIfNeeded(CoresLibOptions options)
    {
        if (Env.BuildConfigurationName._InStri("release") == false)
        {
            return;
        }

        string path = Path.Combine(Env.AppLocalDir, "Config", "CoresLibInternal", "RunLibHealthCheckHistory.txt");

        string tag = $"\"{Env.AppExecutableExeOrDllFileName}\" {Env.BuildConfigurationName} {Env.BuildTimeStamp.ToUniversalTime()._ToDtStr()}";
        
        string body = "";

        try
        {
            if (Lfs.IsFileExists(path))
            {
                body = Lfs.ReadStringFromFile(path);
            }
        }
        catch { }

        var lines = body._GetLines();

        foreach (var line in lines)
        {
            if (line._IsSamei(tag))
            {
                return;
            }
        }

        RunAllEssentialLibraryHealthCheckTest();

        body = tag + "\r\n" + body;

        if (options.DebugMode == DebugMode.ReleaseNoDebugLogs || options.DebugMode == DebugMode.ReleaseNoLogs)
        {
            // Do not write a file
        }
        else
        {
            try
            {
                Lfs.WriteStringToFile(path, body, flags: FileFlags.AutoCreateDirectory);
            }
            catch { }

            try
            {
                Env.PutGitIgnoreFileOnAppLocalDirectory();
            }
            catch { }
        }
    }

    static Once OnceFlag_RunAllEssentialLibraryHealthCheckTest;

    public static void RunAllEssentialLibraryHealthCheckTest()
    {
        if (OnceFlag_RunAllEssentialLibraryHealthCheckTest.IsFirstCall())
        {
            RunAllEssentialLibraryHealthCheckTest_Internal();
        }
    }

    // プロジェクトに含まれているすべての必須ライブラリの一応の動作テストを実施する。これは若干重い処理なので、Daemon モードの場合等のみで実行するのである。
    static void RunAllEssentialLibraryHealthCheckTest_Internal()
    {
        Str.RunStartupTest();

        LocalFileSystem.RunStartupTest();

        PipePointDuplexPipeWrapper.RunStartupTest();

#if CORES_BASIC_DATABASE

        Database.RunStartupTest();

#endif

#if CORES_BASIC_JSON
        Json.RunStartupTest();


#endif

#if CORES_BASIC_SECURITY
        PkiHelper.RunStartupTest();
#endif

#if CORES_BASIC_MISC
        HtmlParser.RunStartupTest();
        SecureShellClient.RunStartupTest();
        ComPortClient.RunStartupTest();
        DnsClientLibBasedDnsResolver.RunTestStartup();
#endif

    }

    public static bool CheckInited()
    {
        if (Inited == false)
            throw new CoresException("Cores Library is not inited.");

        return true;
    }

    public static CoresLibraryResult Free()
    {
        lock (InitLockObj)
        {
            if (Inited == false) throw new ApplicationException("CoresLib is not inited yet.");

            var ret = FreeModules();

            Inited = false;

            CoresLib.Args = null!;
            CoresLib.Options = null!;

            return ret;
        }
    }

    static void InitModules(CoresLibOptions options)
    {
        // Initialize
        ThreadPoolConfigUtil.Module.Init();

        LeakChecker.Module.Init();

        CoresLocalDirs.Module.Init();

        LocalLogRouter.OptionsForSmtpLogRouterInit.TrySetValue(options);
        LocalLogRouter.Module.Init();

        CoresRuntimeStatReporter.Module.Init();

        NetPalDnsClient.Module.Init();

        LocalTcpIpSystem.Module.Init();

        LocalFileSystem.Module.Init();

        LargeFileSystem.Module.Init();

        ResourceFileSystem.Module.Init();

        Hive.Module.Init();

        GlobalMicroBenchmark.Module.Init();

#if CORES_BASIC_GIT
            GitGlobalFs.Module.Init();
#endif // CORES_BASIC_GIT

#if CORES_BASIC_JSON
#if CORES_BASIC_SECURITY
        GlobalCertVault.Module.Init();
#endif  // CORES_BASIC_JSON
#endif  // CORES_BASIC_SECURITY;


        TelnetLocalLogWatcher.Module.Init();

        // After all initialization completed
        LocalLogRouter.PutGitIgnoreFileOnLogDirectory();
        CoresLocalDirs.CreateLocalDirGitIgnore();
    }

    static CoresLibraryResult FreeModules()
    {
        // Finalize
#if CORES_BASIC_JSON
#if CORES_BASIC_SECURITY
        GlobalCertVault.Module.Free();
#endif  // CORES_BASIC_JSON
#endif  // CORES_BASIC_SECURITY;

        TelnetLocalLogWatcher.Module.Free();

#if CORES_BASIC_GIT
            GitGlobalFs.Module.Free();
#endif // CORES_BASIC_GIT

        GlobalMicroBenchmark.Module.Free();

        Hive.Module.Free();

        ResourceFileSystem.Module.Free();

        LargeFileSystem.Module.Free();

        LocalFileSystem.Module.Free();

        int openSockets = LocalTcpIpSystem.Local.GetOpenedSockCount();
        if (openSockets > 0)
        {
            Con.WriteDebug($"Still opening sockets: {openSockets}");
            LeakChecker.Enter(LeakCounterKind.StillOpeningSockets);
        }

        LocalTcpIpSystem.Module.Free();

        NetPalDnsClient.Module.Free();

        CoresRuntimeStatReporter.Module.Free();

        LocalLogRouter.Module.Free();

        CoresLocalDirs.Module.Free();

        LeakCheckerResult leakCheckerResult = LeakChecker.Module.Free();

        ThreadPoolConfigUtil.Module.Free();

        // Print the leak results
        if (Dbg.IsConsoleDebugMode)
        {
            Console.WriteLine();
            leakCheckerResult.Print();
        }

        return new CoresLibraryResult(leakCheckerResult);
    }

    // EXE ファイル自体の更新を試行する
}
