using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GitHubDesktopHans
{
    /// <summary>一条替换规则：正则 + 替换模板（支持 $1..$9、$&amp;、$$）。</summary>
    public sealed class Rule
    {
        public string Section;
        public string Pattern;
        public string Template;
        public Regex Compiled;
    }

    public sealed class RuleSet
    {
        public readonly List<Rule> Main = new List<Rule>();
        public readonly List<Rule> MainDev = new List<Rule>();
        public readonly List<Rule> Renderer = new List<Rule>();
        public readonly List<Rule> RendererDev = new List<Rule>();

        public int Count => Main.Count + MainDev.Count + Renderer.Count + RendererDev.Count;

        /// <summary>从内嵌资源加载基础规则 + 补充规则（extra 追加在末尾，用于覆盖 4.x 新文案与润色）</summary>
        public static RuleSet Load()
        {
            var set = new RuleSet();
            using (var s = typeof(RuleSet).Assembly.GetManifestResourceStream("localization.json"))
                set.AddFromJson(s, append: false);
            using (var s = typeof(RuleSet).Assembly.GetManifestResourceStream("extra.json"))
                set.AddFromJson(s, append: true);
            return set;
        }

        private void AddFromJson(Stream stream, bool append)
        {
            if (stream == null) return;
            using var doc = JsonDocument.Parse(stream);
            foreach (var (name, list) in new (string, List<Rule>)[]
                     { ("main", Main), ("main_dev", MainDev), ("renderer", Renderer), ("renderer_dev", RendererDev) })
            {
                if (!doc.RootElement.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array) continue;
                foreach (var item in arr.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Array || item.GetArrayLength() != 2) continue;
                    var pattern = item[0].GetString();
                    var template = item[1].GetString();
                    if (string.IsNullOrEmpty(pattern) || template == null) continue;
                    var rule = new Rule { Section = name, Pattern = pattern, Template = template };
                    try { rule.Compiled = new Regex(pattern, RegexOptions.CultureInvariant); }
                    catch (ArgumentException) { continue; } // 非法正则直接跳过，避免整轮中断
                    list.Add(rule);
                }
            }
        }
    }

    public static class RulesEngine
    {
        /// <summary>
        /// 4.x 打包产物把 … ’ — 等排版字符写成 \uXXXX 转义，而规则表用的是字面字符。
        /// 只反解「绝不会当作字符串定界符」的排版字符，语法安全。
        /// </summary>
        // 与 Node 版规则引擎保持完全一致：区分大小写，只反解下列小写十六进制转义
        private static readonly Regex TypographicEscapes =
            new Regex(@"\\u(2026|2018|2019|201c|201d|2014|2013|2022|00b7|00a0)", RegexOptions.CultureInvariant);

        public static string NormalizeTypographic(string text) =>
            TypographicEscapes.Replace(text, m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());

        /// <summary>按 JS String.replace 的语义展开替换模板</summary>
        public static string Expand(Match m, string template)
        {
            if (template.IndexOf('$') < 0) return template;
            var sb = new StringBuilder(template.Length + 16);
            for (int i = 0; i < template.Length; i++)
            {
                char c = template[i];
                if (c != '$' || i == template.Length - 1) { sb.Append(c); continue; }
                char n = template[i + 1];
                if (n == '$') { sb.Append('$'); i++; }
                else if (n == '&') { sb.Append(m.Value); i++; }
                else if (n >= '1' && n <= '9')
                {
                    int g = n - '0';
                    sb.Append(g < m.Groups.Count ? m.Groups[g].Value : string.Empty);
                    i++;
                }
                else sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>应用一组规则，返回命中规则数与替换次数</summary>
        public static void Apply(string text, IEnumerable<Rule> rules, out string result, out int hitRules, out int replacements)
        {
            hitRules = 0;
            replacements = 0;
            var current = text;
            foreach (var rule in rules)
            {
                if (rule.Compiled == null) continue;
                var matches = rule.Compiled.Matches(current);
                if (matches.Count == 0) continue;
                hitRules++;
                replacements += matches.Count;
                var sb = new StringBuilder(current.Length + matches.Count * 8);
                int last = 0;
                foreach (Match m in matches)
                {
                    sb.Append(current, last, m.Index - last);
                    sb.Append(Expand(m, rule.Template));
                    last = m.Index + m.Length;
                }
                sb.Append(current, last, current.Length - last);
                current = sb.ToString();
            }
            result = current;
        }
    }
}
