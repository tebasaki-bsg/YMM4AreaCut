using System;
using System.Collections.Generic;
using YukkuriMovieMaker.Commons;

namespace YMM4AreaCut;

/// <summary>YMM4 本体のログ（user\log）に「領域切り抜き：」で始まる行を書く。同じ内容は1回だけ。ログに失敗しても例外は出さない。</summary>
internal static class AreaCutLog
{
    static readonly HashSet<string> written = new();

    public static void Error(string message, Exception? ex)
    {
        try
        {
            string key = message + "|" + ex?.GetType().FullName + "|" + ex?.Message;
            lock (written) { if (!written.Add(key)) return; }
            if (ex != null) Log.Default.Write("領域切り抜き：" + message, ex);
            else Log.Default.Write("領域切り抜き：" + message);
        }
        catch { }
    }
}
