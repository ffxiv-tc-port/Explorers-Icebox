namespace ExplorersIcebox.Util;

/// <summary>走路卡住偵測：vnavmesh 說還在走，但位置一段時間沒有明顯變化。只在框架執行緒用；同一時間只有一個走路工作在等。</summary>
/// <remarks>vnavmesh 出廠不開「卡住自動停」，卡在地形上時 <c>Path.IsRunning</c> 會一直為 true。</remarks>
internal static class StuckWatch
{
    private const float MinMove = 1.0f;
    private const long StuckMs = 10_000;
    /// <summary>同一輪卡住到這麼多次就整個停下。</summary>
    internal const int MaxStucksPerRun = 3;

    private static Vector3 anchor;
    private static long anchorMs;
    private static bool armed;

    internal static void Reset() => armed = false;

    /// <summary>回 true＝卡住了（同時重置，下一次從頭計）。沒有 LocalPlayer 時回 false。</summary>
    internal static bool Check()
    {
        var player = Svc.Objects.LocalPlayer;
        if (player == null)
            return false;

        var pos = player.Position;
        var now = Environment.TickCount64;
        if (!armed || Vector3.Distance(pos, anchor) >= MinMove)
        {
            anchor = pos;
            anchorMs = now;
            armed = true;
            return false;
        }

        if (now - anchorMs < StuckMs)
            return false;

        armed = false;
        return true;
    }

    /// <summary>走路工作偵測到卡住時呼叫：停自己的路徑、記一行；這一輪卡住太多次就讓排程器停下。回 null＝清佇列交給上層重排。</summary>
    internal static bool? OnStuck(string where)
    {
        P.navmesh.StopOwn();
        IslandHelper.StuckCount++;
        Svc.Log.Information($"[Icebox] {where}：{StuckMs / 1000} 秒內位置沒有明顯移動，判定卡住（本輪第 {IslandHelper.StuckCount} 次），停下路徑交給上層重排。");
        if (IslandHelper.Run != null && IslandHelper.StuckCount >= MaxStucksPerRun)
        {
            ChatNotice.Tell($"這一輪走路卡住 {IslandHelper.StuckCount} 次，自動化已停止。");
            Scheduler.SchedulerMain.State = Enums.IceBoxState.EndProcess;
        }
        return null;
    }
}
