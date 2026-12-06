using Dalamud.Plugin.Ipc;

namespace ExplorersIcebox.IPC;

/// <summary>本插件要按的原生視窗出現前，請 YesAlready 暫停會按同一扇窗的功能。</summary>
/// <remarks>契約：YesAlready 沒載入＝照常按；暫停成功或該功能本來就沒開＝照常按；IPC 擲例外或未就緒＝回 false、這一扇不按。
/// 只在框架執行緒呼叫。</remarks>
internal static class YesAlreadyPause
{
    private const int PauseMs = 5000;
    private static ICallGateSubscriber<string, int, bool>? pauseBother;

    internal static bool TryPause(string window, string feature)
    {
        if (!Svc.PluginInterface.InstalledPlugins.Any(p => p.InternalName == "YesAlready" && p.IsLoaded))
            return true;
        try
        {
            pauseBother ??= Svc.PluginInterface.GetIpcSubscriber<string, int, bool>("YesAlready.PauseBother");
            var paused = pauseBother.InvokeFunc(feature, PauseMs);
            Svc.Log.Debug($"[Icebox] YesAlready {feature} 暫停（{window}）：{(paused ? "已暫停" : "本來就沒開")}");
            return true;
        }
        catch (Exception ex)
        {
            Svc.Log.Information($"[Icebox] {window}：暫停 YesAlready 的 {feature} 失敗（{ex.GetType().Name}: {ex.Message}），這一扇不按。");
            return false;
        }
    }
}
