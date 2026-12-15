using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Ipc.Exceptions;
using ECommons.EzIpcManager;
using ExplorersIcebox.Util;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ExplorersIcebox.IPC;

#nullable disable
public class NavmeshIPC
{
    public const string Name = "vnavmesh";
    // 這裡絕對不能指國際服的外掛庫：那裡的 vnavmesh 內部名與台服版完全相同，
    // 加進去會把 API15 的版本裝進台服環境並撞同一個已安裝鍵。一律指本艦隊的 feed。
    public const string Repo = "https://raw.githubusercontent.com/ffxiv-tc-port/DalamudPluginsTC/main/repo.json";
    // 🔴 SafeWrapper.AnyException：vnavmesh 還沒註冊 IPC 時（開場那兩秒、或它根本沒安裝），
    //    呼叫任何一個端點都會擲 IpcNotReadyError。
    //    ⚠️ 用 AnyException 不用 IPCException：後者只攔 IpcNotReadyError，攔不住 IpcTypeMismatchError。
    public NavmeshIPC() => EzIPC.Init(this, Name, SafeWrapper.AnyException);
    public static bool Installed => Utils.HasPlugin(Name);

    [EzIPC("Nav.%m")] public readonly Func<bool> IsReady;
    [EzIPC("Nav.%m")] public readonly Func<float> BuildProgress;
    [EzIPC("Nav.%m")] public readonly Func<bool> Reload;
    [EzIPC("Nav.%m")] public readonly Func<bool> Rebuild;
    // 🔴 簽章必須與提供端一致：vnavmesh 的 Nav.Pathfind 回 Task<List<Vector3>>，不是 Vector3。
    //    型別對不上時 Dalamud 擲 IpcTypeMismatchError，本檔的 SafeWrapper.AnyException 會吞掉並回 default ⇒ 靜默失效。
    [EzIPC("Nav.%m")] public readonly Func<Vector3, Vector3, bool, Task<List<Vector3>>> Pathfind;

    [EzIPC("SimpleMove.%m")] public readonly Func<Vector3, bool, bool> PathfindAndMoveTo;
    [EzIPC("SimpleMove.%m")] public readonly Func<bool> PathfindInProgress;

    [EzIPC("Path.%m")] public readonly Action<List<Vector3>, bool> MoveTo;
    [EzIPC("Path.%m")] public readonly Action Stop;
    [EzIPC("Path.%m")] public readonly Action<bool> SetAlignCamera;
    [EzIPC("Path.%m")] public readonly Func<bool> IsRunning;

    [EzIPC("Query.Mesh.%m")] public readonly Func<Vector3, float, float, Vector3?> NearestPoint;
    [EzIPC("Query.Mesh.%m")] public readonly Func<Vector3, bool, float, Vector3?> PointOnFloor;

    // 帶擁有者端點：送／停都只認自己送的那條。擲 IpcError（舊版 vnavmesh、未就緒）就退回舊端點，30 秒內不再試。
    private const string Owner = "ExplorersIcebox";
    private const long OwnedRetryMs = 30_000;
    private ICallGateSubscriber<List<Vector3>, bool, string, object> moveToOwned;
    private ICallGateSubscriber<string, bool> stopIfOwner;
    private long ownedRetryAt;
    private bool lastSendOwned;

    /// <summary>自動化送路徑一律走這支（帶擁有者優先）。只在框架執行緒呼叫。</summary>
    public void MoveOwn(List<Vector3> waypoints, bool fly)
    {
        if (Environment.TickCount64 >= ownedRetryAt)
        {
            try
            {
                moveToOwned ??= Svc.PluginInterface.GetIpcSubscriber<List<Vector3>, bool, string, object>("vnavmesh.Path.MoveToOwned");
                moveToOwned.InvokeAction(waypoints, fly, Owner);
                lastSendOwned = true;
                return;
            }
            catch (IpcError ex)
            {
                OwnedFailed("Path.MoveToOwned", ex);
            }
        }

        lastSendOwned = false;
        MoveTo(waypoints, fly);
    }

    /// <summary>停自己送的路徑；上一筆是舊端點送的（沒有擁有者）就照舊全停。</summary>
    public void StopOwn()
    {
        if (lastSendOwned && Environment.TickCount64 >= ownedRetryAt)
        {
            try
            {
                stopIfOwner ??= Svc.PluginInterface.GetIpcSubscriber<string, bool>("vnavmesh.Path.StopIfOwner");
                var stopped = stopIfOwner.InvokeFunc(Owner);
                Svc.Log.Debug($"[Icebox] Path.StopIfOwner：{(stopped ? "已停自己的路徑" : "沒有自己的路徑，不動")}");
                return;
            }
            catch (IpcError ex)
            {
                OwnedFailed("Path.StopIfOwner", ex);
            }
        }

        if (Installed && IsRunning())
            Stop();
    }

    private void OwnedFailed(string endpoint, IpcError ex)
    {
        ownedRetryAt = Environment.TickCount64 + OwnedRetryMs;
        Svc.Log.Information($"[Icebox] vnavmesh {endpoint} 用不了（{ex.GetType().Name}），退回不帶擁有者的舊端點（停止時會停掉任何正在走的路徑）。");
    }
}
