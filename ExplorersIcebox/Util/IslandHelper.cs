using ECommons.Logging;
using ExplorersIcebox.Util.PathCreation;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.Marshalling;
using System.Text;
using System.Threading.Tasks;

namespace ExplorersIcebox.Util;

public static class IslandHelper
{
    public static int GoalLoopAmount = 0;
    public static int MaxRouteLoops = 999;
    public static int LoopCounter = 0;
    /// <summary>這一輪路線已跑完的圈數；任務逾時清掉佇列後重排時只排剩下的圈。開始、停止、每輪結束時歸零。</summary>
    public static int RouteLapsDone = 0;
    /// <summary>這一輪走路卡住的次數（<see cref="StuckWatch"/>）；開始時歸零。</summary>
    public static int StuckCount = 0;
    /// <summary>目前這一圈：互動採集過的點、找不到或不能採的點（診斷用，每圈結束記一行後歸零）。</summary>
    public static int LapGathered = 0, LapMissing = 0;
    /// <summary>主視窗目前選的路線（每幀由主視窗寫入，只給畫面與「開始」那一刻抄錄用）。</summary>
    public static KeyValuePair<string, RouteClass.RouteUtil> CurrentRoute;
    /// <summary>這一輪的執行參數；null＝沒有從「開始」進來。</summary>
    public static RunParams? Run;
    public static Dictionary<int, int> SellItems = new();

    public static Vector3 BaseStart = new Vector3(-268, 40, 226);

    /// <summary>按「開始」那一刻抄下的執行參數；排程器與各工作只讀這一份，執行中改主視窗的設定不影響這一輪。</summary>
    public sealed record RunParams(string RouteKey, RouteClass.RouteUtil Route, int GoalLoops, int MaxLoops,
                                   bool RunMaxLoops, bool RunMultiple, int RunAmount, bool SkipSell, int MinItemKeep)
    {
        public int TotalLoops => RunMaxLoops ? MaxLoops : GoalLoops;

        internal static RunParams Capture() => new(CurrentRoute.Key, CurrentRoute.Value, GoalLoopAmount, MaxRouteLoops,
                                                    C.RunMaxLoops, C.RunMultiple, C.RunAmount, C.SkipSell, C.MinimumItemKeep);

        internal string Describe()
            => $"路線 {RouteKey}、目標 {GoalLoops} 圈／最多 {MaxLoops} 圈（{(RunMaxLoops ? "跑最多" : "跑目標")}）、"
             + $"重複 {(RunMultiple ? RunAmount.ToString() : "否")}、略過出售 {SkipSell}、保留 {MinItemKeep}";
    }

    public class ItemGathered
    {
        public int Amount { get; set; }
        public int ItemId { get; set; }
        public HashSet<string> GatherNodes { get; set; } = new();
        public bool IgnoreNode { get; set; }
    }

    public static Dictionary<string, ItemGathered> RouteItems = new();
    public static Dictionary<string, HashSet<ItemData.GatheringNode>> ItemNodeMap = new();

    /// <summary>
    /// Returns the maximum amount of loops that you can do for this route in one set.
    /// <para> Used to check/set that your loop counter isn't more than what if feasable.
    /// </para>
    /// </summary>
    /// <param name="loopAmountGathered"></param>
    /// <returns> [Int] Max Loop Amount</returns>
    public static int IslandLoopCalc(int loopAmountGathered)
    {
        if (loopAmountGathered == 0)
            return 0; // safety to make sure that the amount gathered per loop isn't an invalid number

        int MaxLoops = 0; // Initial start of the maximum amount of loops you can do
        int MinItemKeep = C.MinimumItemKeep; // Minimum amount of items you want to keep (global)
        int MaxAmount = 999; // Maximum amount of items that you can gather

        int ItemCap = MaxAmount - MinItemKeep; // 999 - 500 for example, which would make the max gatherable items 499
        MaxLoops = ItemCap / loopAmountGathered; // 499 / 6 for example. 

        return MaxLoops;
    }

    /// <summary>
    /// Check for how many loops in general that is needed
    /// </summary>
    /// <param name="amountWanted"></param>
    /// <param name="loopAmountGathered"></param>
    /// <returns> [Int] Minimum Amount of Loops </returns>
    public static int MinimumLoopCalc(int amountWanted, int loopAmountGathered)
    {
        return (amountWanted + loopAmountGathered - 1) / loopAmountGathered;
    }

    public static int SellAmount(int loopAmount, int amountGathered, int itemId, int keepAmount)
    {
        const int itemCap = 999;
        int itemSell = 0;

        if (PlayerHelper.GetItemCount(itemId, out int currentCount))
        {
            int plannedGatherAmount = loopAmount * amountGathered;
            int totalAfterGather = currentCount + plannedGatherAmount;

            if (totalAfterGather > itemCap)
            {
                int excess = totalAfterGather - itemCap;
                int surplus = currentCount - keepAmount;

                // Sell only the excess, but also not below keepAmount
                itemSell = Math.Min(excess, Math.Max(0, surplus));
            }
        }

        return itemSell;
    }

    /// <summary>依路線重建 <see cref="RouteItems"/>／<see cref="ItemNodeMap"/>（出售檢查用）。不動圈數欄位：那兩個由主視窗每幀重算。</summary>
    public static void UpdateNumbers(RouteClass.RouteUtil route)
    {
        RouteItems.Clear();
        ItemNodeMap.Clear();

        foreach (var wp in route.RouteWaypoints)
        {
            if (wp.TargetId != 0)
            {
                var Node = ItemData.IslandNodeInfo.Where(x => x.Nodes.Contains(wp.TargetId)).FirstOrDefault();
                if (Node != null)
                {
                    foreach (var item in Node.ItemIds)
                    {
                        string itemName = ItemData.IslandItems[item].ItemName;
                        if (!RouteItems.ContainsKey(itemName))
                        {
                            RouteItems[itemName] = new ItemGathered
                            {
                                Amount = 1,
                                ItemId = item,
                                GatherNodes = { Node.GatherName },
                                IgnoreNode = false
                            };
                        }
                        else
                        {
                            RouteItems[itemName].Amount += 1;
                            RouteItems[itemName].GatherNodes.Add(Node.GatherName);
                        }

                        if (!ItemNodeMap.ContainsKey(itemName))
                            ItemNodeMap[itemName] = new();

                        ItemNodeMap[itemName].Add(Node);
                    }
                }
            }
        }

        // Used to update each of the values to check and see what can be ignored
        foreach (var kvp in RouteItems)
        {
            var itemName = kvp.Key;
            var gathered = kvp.Value;

            if (!ItemNodeMap.TryGetValue(itemName, out var nodes)) continue;

            if (nodes.Count <= 1)
            {
                gathered.IgnoreNode = false;
            }
            else
            {
                // Ignore only if ANY of the nodes contains other items too
                gathered.IgnoreNode = nodes.Count > 1 && nodes.All(n => n.ItemIds.Count > 1);
            }
        }
    }

    public static void UpdateCounters(Dictionary<string, ItemGathered> routeItems)
    {
        GoalLoopAmount = 0;
        MaxRouteLoops = 999;

        foreach (var kvp in routeItems)
        {
            var itemName = kvp.Key;
            var gathered = kvp.Value;

            if (gathered.IgnoreNode)
                continue;
            else
            {
                var AmountWanted = C.ItemGatherAmount.GetValueOrDefault(itemName);

                GoalLoopAmount = Math.Max(GoalLoopAmount, MinimumLoopCalc(AmountWanted, gathered.Amount));
                MaxRouteLoops = Math.Min(MaxRouteLoops, IslandLoopCalc(gathered.Amount));
            }
        }
    }

    /// <summary>從收納袋可見的節點推出售位置；看不到的物品位置記 -1，並從待賣清單拿掉（不拿 0 或舊位置去賣）。</summary>
    public static void UpdateShopCallback()
    {
        PluginLog.Debug("- - - Starting to update callbacks - - - ");
        var callback = 0;
        foreach (var item in ItemData.IslandItems)
        {
            if (Utils.IsNodeVisible("MJIPouch", 1, 8, item.Value.NodeId, 2))
            {
                item.Value.SellSlot = callback;
                callback += 1;
                PluginLog.Debug($"Updated {item.Key} | {ItemData.IslandItems[item.Key].ItemName} callback to {item.Value.SellSlot}");
            }
            else
            {
                item.Value.SellSlot = -1;
                PluginLog.Debug($"No value was found for {item.Key}, setting to -1");
            }
        }

        var missing = SellItems.Keys.Where(id => !ItemData.IslandItems.TryGetValue(id, out var info) || info.SellSlot < 0).ToList();
        foreach (var id in missing)
            SellItems.Remove(id);
        Svc.Log.Information($"[Icebox] 收納袋可見物品節點 {callback} 個；要賣的 {SellItems.Count + missing.Count} 種裡找不到位置的 {missing.Count} 種"
                            + (missing.Count > 0 ? $"（{string.Join("、", missing)}）" : "") + "。");
        if (missing.Count > 0)
            ChatNotice.Tell($"收納袋裡找不到 {missing.Count} 種要賣的物品的位置，這幾種這一輪不賣（避免賣錯）。");
    }
}
