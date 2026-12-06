using ECommons.Automation.NeoTaskManager;
using ECommons.Logging;
using ExplorersIcebox.Config;
using ExplorersIcebox.IPC;
using ExplorersIcebox.Scheduler;
using ExplorersIcebox.Ui;
using ExplorersIcebox.Ui.MainWindow;
using ExplorersIcebox.Util;
using Pictomancy;

namespace ExplorersIcebox;

public sealed class ExplorersIcebox : IDalamudPlugin
{
    public string Name => "ExplorersIcebox";

    private static GeneralConfig? Config;
    private static GatherRoutes? GatherRoutesConfig;

    // Lazy-loaded static config accessor
    public static GeneralConfig C => Config ??= LoadConfig<GeneralConfig>();
    public static GatherRoutes G => GatherRoutesConfig ??= LoadConfig<GatherRoutes>();

    public static GatherRoutes EmbedRoutes => embeddedRoutes ??= LoadEmbeddedConfig<GatherRoutes>("ExplorersIcebox.Routes.CustomRoutes.yaml");
    private static GatherRoutes? embeddedRoutes;

    private static T LoadConfig<T>() where T : IYamlConfig, new()
    {
        var path = typeof(T).GetProperty("ConfigPath")!.GetValue(null)!.ToString()!;
        var config = YamlConfig.Load<T>(path);

        if (config == null)
        {
            PluginLog.Warning($"[{typeof(T).Name}] Config was null. Creating new default.");
            config = new T();
            YamlConfig.Save(config, path);
        }

        PluginLog.Information($"[{typeof(T).Name}] Loaded from {path}");
        return config;
    }

    private static T LoadEmbeddedConfig<T>(string resourceName) where T : IYamlConfig, new()
    {
        var config = YamlConfig.LoadFromResource<T>(resourceName);

        if (config == null)
        {
            PluginLog.Warning($"[{typeof(T).Name}] Embedded config was null. Returning new default.");
            config = new T();
        }

        PluginLog.Information($"[{typeof(T).Name}] Loaded from embedded resource: {resourceName}");
        return config;
    }



    internal static ExplorersIcebox P = null!;

    // Window Systems for the plugin (nice and neatly)
    internal WindowSystem windowSystem;
    internal MainWindow mainWindow;
    internal DebugWindow debugWindow;

    // Taskmanager from Ecommons (bless)
    internal TaskManager taskManager;

    // Internal IPC's from other plugins
    internal NavmeshIPC navmesh;
    private StopAllIpc? stopAllIpc;

    public ExplorersIcebox(IDalamudPluginInterface pi)
    {
        P = this;
        ECommonsMain.Init(pi, P, ECommons.Module.DalamudReflector, ECommons.Module.ObjectFunctions);
        // 幀時鐘排在本插件所有 Framework.Update 處理器之前：同一插件共用一個 try/catch，排前面的擲例外會連累後面的。
        AddonPressGuard.EnsureClock();
        Util.File_Migration.UpdateItemConfig();

        //IPC's that are used
        navmesh = new();

        // all the windows
        windowSystem = new();
        mainWindow = new();
        debugWindow = new();

        Svc.PluginInterface.UiBuilder.Draw += windowSystem.Draw;
        Svc.PluginInterface.UiBuilder.OpenMainUi += () =>
        {
            mainWindow.IsOpen = true;
        };
        /* 
        Svc.PluginInterface.UiBuilder.OpenConfigUi += () =>
        {
            
        }; 
        */
        EzCmd.Add("/explorersicebox", OnCommand, """
            Open plugin interface
            /icebox - alias for /explorersicebox
            /explorersicebox s|settings - Opens the workshop menu
            /icebox stop - 停止無人島自動化
            """);
        EzCmd.Add("/icebox", OnCommand);

        taskManager = new(new(abortOnTimeout: true, timeLimitMS: 20000, showDebug: true));

        Init();

        Svc.Framework.Update += Tick;
        stopAllIpc = new();
    }

    public void Init()
    {
        
    }

    private void Tick(object _)
    {
        stopAllIpc?.ProcessPending();
        if (YamlConfig.PendingNotice is { } notice && Svc.ClientState.IsLoggedIn)
        {
            YamlConfig.PendingNotice = null;
            Svc.Chat.PrintError(notice, Util.ChatNotice.Tag);
        }
        if (Svc.Objects.LocalPlayer != null)
        {
            SchedulerMain.Tick();
        }
        // 🔴 沒有 LocalPlayer（登入畫面／過場／換區）時「只有真的有東西要停」才去停：無條件呼叫 DisablePlugin()
        //    等於每一幀重跑整段停止流程，開場 vnavmesh 的 IPC 還沒註冊時每次都擲 IpcNotReadyError。
        else if (SchedulerMain.State != Enums.IceBoxState.Idle || taskManager.NumQueuedTasks > 0)
        {
            SchedulerMain.DisablePlugin();
        }
    }

    public void Dispose()
    {
        // 自動化進行中被停用：先停自己送出的導航，不然角色會走完那條路徑。
        if (SchedulerMain.State != Enums.IceBoxState.Idle || taskManager.NumQueuedTasks > 0)
            Safe(() => SchedulerMain.DisablePlugin());
        Safe(() => mainWindow.FlushPendingSave());
        Safe(() => stopAllIpc?.Dispose());
        Safe(() => Svc.Framework.Update -= Tick);
        Safe(AddonPressGuard.ForceTeardown);
        Safe(() => Svc.PluginInterface.UiBuilder.Draw -= windowSystem.Draw);
        ECommonsMain.Dispose();
        if (pictoInitialized)
            Safe(PictoService.Dispose);
    }

    // Pictomancy 只有除錯分頁會畫：第一次打開那些分頁才初始化（編著色器、解析 VFX、訂 Framework.Update），平常載入不付這筆。
    private static bool pictoInitialized;

    /// <summary>除錯分頁要用 Pictomancy 前呼叫；只在框架執行緒。初始化擲例外時記一次 Error、之後不再試。</summary>
    internal static void EnsurePicto()
    {
        if (pictoInitialized)
            return;
        pictoInitialized = true;
        try
        {
            PictoService.Initialize(Svc.PluginInterface);
        }
        catch (Exception ex)
        {
            Svc.Log.Error(ex, "[Icebox] Pictomancy 初始化失敗，除錯分頁的繪圖不可用。");
        }
    }

    private void OnCommand(string command, string args)
    {
        if (args.EqualsIgnoreCaseAny("d", "debug"))
        {
            debugWindow.IsOpen = !debugWindow.IsOpen;
        }
        else if (args.EqualsIgnoreCaseAny("s", "settings"))
        {
            
        }
        else if (args.EqualsIgnoreCaseAny("stop"))
        {
            StopAllIpc.StopNow("指令 /icebox stop");
            Svc.Chat.Print("無人島自動化已停止（原本就沒在跑則不動作）。", Util.ChatNotice.Tag);
        }
        else
        {
            mainWindow.IsOpen = !mainWindow.IsOpen;
        }
    }
}
