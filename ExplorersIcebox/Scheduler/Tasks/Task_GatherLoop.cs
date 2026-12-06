using ExplorersIcebox.Scheduler;
using ExplorersIcebox.Util;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ExplorersIcebox.Scheduler.Tasks
{
    internal static class Task_GatherLoop
    {
        /// <summary>重排時離營地超過這個距離就先回營地，不從半路沿「營地→採集區」的路點直線走。</summary>
        private const float ResumeFromBaseRange = 10f;

        public static void Enqueue()
        {
            var run = IslandHelper.Run;
            if (run == null)
                return;

            var totalLoops = run.TotalLoops;
            var remainingLoops = Math.Max(0, totalLoops - IslandHelper.RouteLapsDone);
            if (IslandHelper.RouteLapsDone > 0)
                Svc.Log.Information($"[Icebox] 路線中斷後重排：這一輪已跑完 {IslandHelper.RouteLapsDone}/{totalLoops} 圈，只排剩下的 {remainingLoops} 圈。");

            if (remainingLoops > 0)
            {
                var distance = PlayerHelper.GetDistanceToPlayer(IslandHelper.BaseStart);
                if (distance > ResumeFromBaseRange)
                {
                    Svc.Log.Information($"[Icebox] 離營地 {distance:F0} 米，先回營地再從頭走路線（已完成的圈數保留）。");
                    SchedulerMain.State = Enums.IceBoxState.Start;
                    return;
                }

                Task_GatherMode.Enqueue();
                foreach (var wpList in run.Route.BaseToLocation)
                {
                    Task_BaseToGather.Enqueue(wpList.Waypoints, wpList.Mount, wpList.Fly);
                }
            }

            IslandHelper.LapGathered = 0;
            IslandHelper.LapMissing = 0;
            for (var i = 0; i < remainingLoops; i++)
            {
                foreach (var entry in run.Route.RouteWaypoints)
                {
                    Task_IslandInteract.Enqueue(entry.Waypoints, entry.TargetId, entry.Mount, entry.Fly);
                }
                P.taskManager.Enqueue(() =>
                {
                    IslandHelper.RouteLapsDone++;
                    Svc.Log.Information($"[Icebox] 第 {IslandHelper.RouteLapsDone}/{totalLoops} 圈完成：採了 {IslandHelper.LapGathered} 點、找不到或不能採 {IslandHelper.LapMissing} 點。");
                    IslandHelper.LapGathered = 0;
                    IslandHelper.LapMissing = 0;
                }, "Route lap done");
            }
            P.taskManager.Enqueue(() => CheckLoopCount(), "Checking loop count");
        }

        internal static bool? CheckLoopCount()
        {
            var run = IslandHelper.Run;
            if (run == null)
                return null;

            Svc.Log.Debug($"Current loop count: {IslandHelper.LoopCounter}");
            Svc.Log.Debug($"Max total loops: {run.TotalLoops}");
            int RepeatAmount = run.RunAmount;
            IslandHelper.LoopCounter += 1;
            IslandHelper.RouteLapsDone = 0;
            if (run.RunMultiple && IslandHelper.LoopCounter < RepeatAmount)
            {
                Svc.Log.Debug($"Run multiple loops were enabled. \n" +
                              $"Current Loop: {IslandHelper.LoopCounter} \n" +
                              $"Repeat Amount: {RepeatAmount}");
                SchedulerMain.State = Enums.IceBoxState.Start;
            }
            else
            {
                SchedulerMain.State = Enums.IceBoxState.EndProcess;
            }

            return true;
        }
    }
}
