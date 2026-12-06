using ECommons.Throttlers;
using ExplorersIcebox.Enums;
using ExplorersIcebox.IPC;
using ExplorersIcebox.Scheduler.Tasks;
using ExplorersIcebox.Util;
using static ExplorersIcebox.Enums.IceBoxState;

namespace ExplorersIcebox.Scheduler
{
    internal static unsafe class SchedulerMain
    {
        /// <summary>無人島（無名島）的 TerritoryType。</summary>
        internal const uint IslandTerritory = 1055;

        /// <summary>同一個狀態連續重排到這麼多次（每次都是逾時清佇列）就停下並提示。</summary>
        private const int MaxStateRetries = 3;

        /// <summary>現在的場地能不能開始；null＝可以。主視窗每幀呼叫，只做便宜的判斷。</summary>
        internal static string? PlaceBlockReason()
            => PlayerHelper.IsInZone(IslandTerritory) ? null : $"不在無人島（目前地區 {Svc.ClientState.TerritoryType}）";

        /// <summary>使用者按「開始」。不在島上、沒有 vnavmesh、沒選路線時拒絕並在聊天欄說明。</summary>
        internal static bool EnablePlugin()
        {
            var reason = PlaceBlockReason();
            if (reason == null && !NavmeshIPC.Installed)
                reason = "沒有安裝或沒有啟用 vnavmesh";
            if (reason == null && IslandHelper.CurrentRoute.Key == null)
                reason = "還沒選好路線";
            if (reason != null)
            {
                ChatNotice.Tell($"{reason}，不能開始。");
                return false;
            }

            IslandHelper.Run = IslandHelper.RunParams.Capture();
            IslandHelper.LoopCounter = 0;
            IslandHelper.RouteLapsDone = 0;
            IslandHelper.StuckCount = 0;
            ResetRetryCounters();
            State = Start;
            Svc.Log.Information($"[Icebox] 開始：{IslandHelper.Run.Describe()}");
            return true;
        }

        /// <summary>停止自動化。已經停著就什麼都不做。</summary>
        /// <remarks>
        /// 🔴 這支會被 <c>ExplorersIcebox.Tick</c> 從「沒有 LocalPlayer」那條分支叫到，而那是每一幀。
        /// 底下的停止流程在「本來就停著」的時候全是空操作，卻會每幀對 vnavmesh 送一次 IPC：
        /// 它還沒註冊完（開場那兩秒）就是每幀一個 IpcNotReadyError。呼叫端也有一道同樣的閘門，這裡是第二層。
        /// </remarks>
        internal static bool DisablePlugin()
        {
            // 早退條件刻意連 vnavmesh 有沒有在跑一起判，這樣「早退」與「跑完整段」在行為上完全等價：
            // 使用者在閒置狀態按「停止」時，該停的路徑照樣會被停掉，不會因為這道閘門而少做事。
            if (State == Idle && P.taskManager.NumQueuedTasks == 0 && !NavmeshRunning())
                return true;

            var wasRunning = State != Idle || P.taskManager.NumQueuedTasks > 0;
            IslandHelper.LoopCounter = 0;
            IslandHelper.RouteLapsDone = 0;
            P.taskManager.Abort();
            // 執行中停：只停自己送的路徑（舊版 vnavmesh 退回全停）；閒置時按停止照舊全停（使用者自己按的）。
            if (wasRunning)
                P.navmesh.StopOwn();
            else if (NavmeshRunning())
                P.navmesh.Stop();
            State = Idle;
            IslandHelper.Run = null;
            return true;
        }

        /// <summary>vnavmesh 有沒有裝、而且正在走路。沒裝／還沒註冊 IPC 一律回 false（fail-safe）。</summary>
        private static bool NavmeshRunning() => NavmeshIPC.Installed && P.navmesh.IsRunning();

        internal static IceBoxState State = Idle;

        private static IceBoxState lastEnqueuedState = Idle;
        private static int stateRepeats;

        private static void ResetRetryCounters()
        {
            lastEnqueuedState = Idle;
            stateRepeats = 0;
        }

        internal static void Tick()
        {
            if (State != Idle && IslandHelper.Run != null && !PlayerHelper.IsInZone(IslandTerritory))
            {
                ChatNotice.Tell($"已離開無人島（目前地區 {Svc.ClientState.TerritoryType}），自動化已停止。");
                DisablePlugin();
                return;
            }

            if (Throttles.GenericThrottle && P.taskManager.NumQueuedTasks == 0 && State != Idle)
            {
                if (IslandHelper.Run == null)
                {
                    Svc.Log.Information($"[Icebox] 狀態 {State} 但沒有執行參數（不是從「開始」進來的），停止。");
                    DisablePlugin();
                    return;
                }

                if (!NoteEnqueue(State))
                    return;

                switch (State)
                {
                    case IceBoxState.Start:
                        Task_ReturnToBase.Enqueue();
                        break;
                    case IceBoxState.CheckSell:
                        Task_SellCheck.Enqueue();
                        Task_UpdateShop.Enqueue();
                        break;
                    case IceBoxState.SellToNpc:
                        Svc.Log.Information($"NPC Sell State Active");
                        Task_SellItems.Enqueue();
                        break;
                    case IceBoxState.RunRoute:
                        Svc.Log.Information("Run Route State");
                        Task_GatherLoop.Enqueue();
                        break;
                    default:
                        Svc.Log.Information("Route has been completed, stopping");
                        DisablePlugin();
                        break;
                }
            }
        }

        /// <summary>記下這次要排哪個狀態；回營地、出售前檢查、出售連續重排太多次就停下並提示（回 false）。</summary>
        /// <remarks>採集路線不設上限：逾時重排本來就只排剩下的圈，卡住另有偵測。</remarks>
        private static bool NoteEnqueue(IceBoxState state)
        {
            stateRepeats = state == lastEnqueuedState ? stateRepeats + 1 : 0;
            lastEnqueuedState = state;
            if (state is not (IceBoxState.Start or IceBoxState.CheckSell or IceBoxState.SellToNpc) || stateRepeats < MaxStateRetries)
                return true;

            var step = state switch
            {
                IceBoxState.Start => "回營地",
                IceBoxState.CheckSell => "開收納袋確認出售位置",
                _ => "向收購小員出售",
            };
            ChatNotice.Tell($"「{step}」連續 {stateRepeats} 次逾時沒完成，自動化已停止。");
            DisablePlugin();
            return false;
        }
    }
}
