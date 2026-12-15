namespace ExplorersIcebox.Util;

/// <summary>給使用者看的聊天欄提示（同時寫一行 Information）。只在框架執行緒呼叫。</summary>
internal static class ChatNotice
{
    internal const string Tag = "Explorer's Icebox";

    internal static void Tell(string message)
    {
        Svc.Log.Information($"[Icebox] {message}");
        Svc.Chat.Print(message, Tag);
    }
}
