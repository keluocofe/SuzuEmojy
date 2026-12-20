using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace SuzuEmojy.WinUI.Services;

internal sealed class StickerSearch
{
    private static readonly string[][] Synonyms =
    {
        new[] { "早上好", "早安", "早呀" },
        new[] { "晚上好", "晚安", "晚安啦" },
        new[] { "开心", "高兴", "快乐" },
        new[] { "睡觉", "睡了", "睡眠" },
        new[] { "比心", "爱心" },
        new[] { "困", "好困", "犯困", "困倦", "瞌睡", "想睡", "疲惫", "困了" },
        new[] { "打哈欠", "哈欠", "打呵欠", "呵欠" },
        new[] { "大笑", "笑死", "爆笑", "哈哈哈" },
        new[] { "难过", "伤心", "悲伤" },
    };

    // Keep derived text only while the corresponding snapshot strings are alive.
    private readonly ConditionalWeakTable<string, Phonetics> _phonetics = new();
    private string _query = "";
    private string[] _terms = Array.Empty<string>();

    internal bool Matches(string keywords, string query, string? filename = null)
    {
        if (_query != query)
        {
            _terms = Terms(query);
            _query = query;
        }
        if (_terms.Length>1 && keywords.Contains(query,StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var term in _terms)
        {
            if (Contains(keywords, term) || (filename != null && Contains(filename, term))) continue;
            return false;
        }
        return true;
    }

    // Preserve literal matches. For longer descriptions, split joined attributes
    // and actions before running the same all-terms test as ordinary tag searches.
    private static string[] Terms(string query)
    {
        string text=query.Trim();
        if(text.Length>4)
        {
            text=Regex.Replace(text,@"^(?:帮我|请)?(?:找一?下|搜一?下|找|搜|来|给我)(?:一张|个|张)?","");
            text=Regex.Replace(text,@"(?:的)?(?:表情包|表情图|贴纸|表情)$","");
            text=Regex.Replace(text,@"([红橙黄绿青蓝紫粉黑白灰银金棕茶])色?(?:头发|发色|发)", " $1发 ");
            text=Regex.Replace(text,@"(打哈欠|比心|大笑|微笑|捂脸|流泪|挥手|睡觉|生气|开心|难过|困倦|犯困|好困|困|晚安|早上好|晚上好)", " $1 ");
            text=Regex.Replace(text,@"(?:的|得|正在|在|很|角色|人物|样子)(?=\s|$)"," ");
            text=Regex.Replace(text,@"(?:角色|人物)(?=[^\s])"," ");
        }
        var terms=text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        return terms.Length==0 ? query.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries) : terms;
    }

    private bool Contains(string text, string term)
    {
        if (text.Contains(term, StringComparison.OrdinalIgnoreCase)) return true;
        if (term.Length==2 && term[1]=='发' &&
            (text.Contains(term[0]+"头发") || text.Contains(term[0]+"色头发") || text.Contains(term[0]+"色发"))) return true;
        if (char.IsAsciiLetter(term[0]))
        {
            var phonetics = _phonetics.GetValue(text, static value => Pinyin.Convert(value));
            return phonetics.Full.Contains(term, StringComparison.OrdinalIgnoreCase)
                || (phonetics.Full.Contains('v') &&
                    phonetics.Full.Replace('v', 'u').Contains(term, StringComparison.OrdinalIgnoreCase))
                || phonetics.Initials.Contains(term, StringComparison.OrdinalIgnoreCase);
        }
        foreach (var group in Synonyms)
        {
            if (Array.IndexOf(group, term) < 0) continue;
            foreach (string word in group)
                if (text.Contains(word, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    private sealed record Phonetics(string Full, string Initials);

    // Windows ICU handles phrases such as 重庆. Only join syllables within one
    // contiguous Chinese run, so initials cannot accidentally span unrelated tags.
    private sealed class Pinyin : SafeHandleZeroOrMinusOneIsInvalid
    {
        private static readonly Pinyin? Converter = Open();
        private static readonly Phonetics Empty = new("", "");

        private Pinyin(IntPtr value) : base(true) => SetHandle(value);
        protected override bool ReleaseHandle()
        {
            utrans_close(handle);
            return true;
        }

        private static Pinyin? Open()
        {
            try
            {
                int status = 0;
                var pointer = utrans_openU("Han-Latin", -1, 0, IntPtr.Zero, 0, IntPtr.Zero, ref status);
                return pointer == IntPtr.Zero ? null : new Pinyin(pointer);
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                return null;
            }
        }

        internal static Phonetics Convert(string text)
        {
            if (Converter == null) return Empty;
            var full = new StringBuilder();
            var initials = new StringBuilder();
            int index = 0;
            while (index < text.Length)
            {
                if (!IsHan(text[index])) { index++; continue; }
                int start = index++;
                while (index < text.Length && IsHan(text[index])) index++;
                int length = index - start;
                int limit = length;
                var buffer = new char[checked(length * 10 + 1)];
                text.CopyTo(start, buffer, 0, length);
                int status = 0;
                lock (Converter)
                    utrans_transUChars(Converter, buffer, ref length, buffer.Length, 0, ref limit, ref status);
                if (status > 0) continue;
                var latin = new string(buffer, 0, length).Normalize(NormalizationForm.FormD);
                bool first = true;
                foreach (char letter in latin)
                {
                    if (letter == ' ') { first = true; continue; }
                    // Preserve ü as v for Chinese keyboard spelling and strip tones.
                    if (letter == '\u0308' && full.Length > 0 && full[^1] == 'u')
                        full[^1] = 'v';
                    if (!char.IsAsciiLetter(letter)) continue;
                    if (first) initials.Append(letter);
                    full.Append(letter);
                    first = false;
                }
                full.Append(' ');
                initials.Append(' ');
            }
            return new Phonetics(full.ToString(), initials.ToString());
        }

        private static bool IsHan(char c) => c is >= '\u3400' and <= '\u9fff' or >= '\uf900' and <= '\ufaff';

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("icuin.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr utrans_openU(string id, int length, int direction, IntPtr rules,
            int rulesLength, IntPtr parseError, ref int status);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("icuin.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern void utrans_transUChars(Pinyin converter, [In, Out] char[] buffer,
            ref int length, int capacity, int start, ref int limit, ref int status);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("icuin.dll", ExactSpelling = true)]
        private static extern void utrans_close(IntPtr converter);
    }
}
