using ExplorersIcebox.Util;
using System.Collections.Generic;

namespace ExplorersIcebox.Scheduler.Tasks
{
    internal static class Task_SellCheck
    {
        internal static bool SellToShop = false;

        public static void Enqueue()
        {
            P.taskManager.Enqueue(() => SellCheck(), "Checking if need to sell to vendor");
        }

        /// <summary>算這一輪要賣什麼。要賣時狀態留在 CheckSell，等收納袋的出售位置更新完才切到 SellToNpc（見 <see cref="Task_UpdateShop"/>）。</summary>
        internal static bool? SellCheck()
        {
            Svc.Log.Information("Starting Sell Check");
            IslandHelper.SellItems.Clear();
            SellToShop = false;
            var run = IslandHelper.Run;
            if (run == null)
                return null;

            int LoopCount = run.RunMaxLoops ? run.MaxLoops : Math.Min(run.GoalLoops, run.MaxLoops);
            LoopCount = Math.Max(0, LoopCount - IslandHelper.RouteLapsDone);

            IslandHelper.UpdateNumbers(run.Route);
            foreach (var item in IslandHelper.RouteItems)
            {
                if (item.Value.IgnoreNode == true)
                    continue;
                if (ItemData.AlwaysIgnoreSell.Contains(item.Value.ItemId))
                    continue;

                int gatherAmount = item.Value.Amount;
                int itemId = item.Value.ItemId;

                int ItemSell = IslandHelper.SellAmount(LoopCount, gatherAmount, itemId, run.MinItemKeep);
                if (ItemSell > 0)
                {
                    IslandHelper.SellItems.Add(itemId, ItemSell);
                    SellToShop = true;
                }
            }

            if (run.SkipSell || !SellToShop)
            {
                Svc.Log.Debug($"Skip Sell Enabled? {run.SkipSell}");
                Svc.Log.Debug($"Sell to Shop? {SellToShop}");
                Svc.Log.Debug($"Changing state to run route");
                IslandHelper.SellItems.Clear();
                SchedulerMain.State = Enums.IceBoxState.RunRoute;
            }
            else
            {
                Svc.Log.Information($"[Icebox] 這一輪要賣 {IslandHelper.SellItems.Count} 種（{string.Join("、", IslandHelper.SellItems.Select(x => $"{x.Key}×{x.Value}"))}），先開收納袋更新出售位置。");
            }

            Svc.Log.Information($"Sell check is complete. State is: {SchedulerMain.State}");
            return true;
        }
    }
}
