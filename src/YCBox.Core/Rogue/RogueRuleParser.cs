using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace YCBox.Core.Rogue
{
    /// <summary>流氓软件克星的一条厂商规则（对应上游 RuleCatalog.VendorRule）。</summary>
    public sealed class VendorRuleData
    {
        public string Name { get; set; }
        public string Snark { get; set; }
        public int Boost { get; set; }
        public bool BehaviorOnly { get; set; }
        public string[] Patterns { get; set; } = new string[0];
        public string[] BadComponents { get; set; } = new string[0];
    }

    /// <summary>
    /// 从上游源码 RogueCleanerV2.cs 里把厂商规则表（RuleCatalog.Vendors）读成数据。
    /// 只认字符串、整数、true/false 和字符串数组这几种写法，不执行任何代码；
    /// 遇到不认识的字段或写法就整体放弃（说明上游改了格式，要等 YCBox 跟着更新）。
    /// </summary>
    public static class RogueRuleParser
    {
        private const string TableStart = "VendorRule[] Vendors = new VendorRule[]";

        public sealed class ParsedSource
        {
            public string Version { get; internal set; }
            public List<VendorRuleData> Rules { get; internal set; }
        }

        public static ParsedSource Parse(string source)
        {
            if (string.IsNullOrEmpty(source))
                throw new InvalidDataException("上游源码是空的。");
            var start = source.IndexOf(TableStart, StringComparison.Ordinal);
            if (start < 0 || source.IndexOf(TableStart, start + 1, StringComparison.Ordinal) >= 0)
                throw new InvalidDataException("在上游源码里找不到厂商规则表，上游可能改了写法，需要等 YCBox 更新。");

            var reader = new Reader(source, start + TableStart.Length);
            var rules = new List<VendorRuleData>();
            reader.Expect("{");
            while (!reader.TryTake("}"))
            {
                rules.Add(ReadRule(reader));
                if (!reader.TryTake(","))
                {
                    reader.Expect("}");
                    break;
                }
            }
            reader.Expect(";");
            return new ParsedSource { Version = ReadVersion(source), Rules = rules };
        }

        private static VendorRuleData ReadRule(Reader reader)
        {
            reader.Expect("new");
            reader.Expect("VendorRule");
            reader.Expect("{");
            var rule = new VendorRuleData();
            var seen = new HashSet<string>();
            while (!reader.TryTake("}"))
            {
                var field = reader.Identifier();
                if (!seen.Add(field))
                    throw reader.Error("字段 " + field + " 写了两次");
                reader.Expect("=");
                switch (field)
                {
                    case "Name": rule.Name = reader.String(); break;
                    case "Snark": rule.Snark = reader.String(); break;
                    case "Boost": rule.Boost = reader.Integer(); break;
                    case "BehaviorOnly": rule.BehaviorOnly = reader.Boolean(); break;
                    case "Patterns": rule.Patterns = reader.StringArray(); break;
                    case "BadComponents": rule.BadComponents = reader.StringArray(); break;
                    default: throw new InvalidDataException("上游规则多了新字段 " + field + "，需要等 YCBox 更新后才能使用新规则。");
                }
                if (!reader.TryTake(","))
                {
                    reader.Expect("}");
                    break;
                }
            }
            if (string.IsNullOrWhiteSpace(rule.Name))
                throw reader.Error("有一条规则没有名字");
            return rule;
        }

        /// <summary>public const string Version = "2.0.16";（找不到就是 null）</summary>
        private static string ReadVersion(string source)
        {
            const string marker = "const string Version = ";
            var at = source.IndexOf(marker, StringComparison.Ordinal);
            if (at < 0)
                return null;
            try
            {
                var version = new Reader(source, at + marker.Length).String();
                return version.Length <= 20 && version.All(c => char.IsDigit(c) || c == '.') ? version : null;
            }
            catch (InvalidDataException)
            {
                return null;
            }
        }

        /// <summary>极简的 C# 词法读取：跳过空白和注释，读标点、标识符、数字、字符串。</summary>
        private sealed class Reader
        {
            private readonly string _text;
            private int _pos;

            public Reader(string text, int pos)
            {
                _text = text;
                _pos = pos;
            }

            public InvalidDataException Error(string what)
            {
                var line = 1;
                for (var i = 0; i < _pos && i < _text.Length; i++)
                    if (_text[i] == '\n')
                        line++;
                return new InvalidDataException("上游规则表的格式看不懂（第 " + line + " 行：" + what + "），需要等 YCBox 更新。");
            }

            private void Skip()
            {
                while (_pos < _text.Length)
                {
                    var c = _text[_pos];
                    if (char.IsWhiteSpace(c) || c == '\uFEFF')
                        _pos++;
                    else if (c == '/' && Peek(1) == '/')
                    {
                        while (_pos < _text.Length && _text[_pos] != '\n')
                            _pos++;
                    }
                    else if (c == '/' && Peek(1) == '*')
                    {
                        var end = _text.IndexOf("*/", _pos + 2, StringComparison.Ordinal);
                        if (end < 0)
                            throw Error("注释没有结束");
                        _pos = end + 2;
                    }
                    else
                        break;
                }
            }

            private char Peek(int offset) => _pos + offset < _text.Length ? _text[_pos + offset] : '\0';

            public bool TryTake(string token)
            {
                Skip();
                if (string.CompareOrdinal(_text, _pos, token, 0, token.Length) != 0)
                    return false;
                // 关键字后面不能紧跟标识符字符（"new" 不能匹配 "newer"）
                if (char.IsLetter(token[0]) && IsIdentifierChar(Peek(token.Length)))
                    return false;
                _pos += token.Length;
                return true;
            }

            public void Expect(string token)
            {
                if (!TryTake(token))
                    throw Error("这里应该是“" + token + "”");
            }

            private static bool IsIdentifierChar(char c) => char.IsLetterOrDigit(c) || c == '_';

            public string Identifier()
            {
                Skip();
                var start = _pos;
                while (_pos < _text.Length && IsIdentifierChar(_text[_pos]))
                    _pos++;
                if (_pos == start || char.IsDigit(_text[start]))
                    throw Error("这里应该是字段名");
                return _text.Substring(start, _pos - start);
            }

            public int Integer()
            {
                Skip();
                var start = _pos;
                if (Peek(0) == '-')
                    _pos++;
                while (_pos < _text.Length && char.IsDigit(_text[_pos]))
                    _pos++;
                if (!int.TryParse(_text.Substring(start, _pos - start), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
                    || value < -1000 || value > 1000)
                    throw Error("这里应该是一个整数");
                return value;
            }

            public bool Boolean()
            {
                if (TryTake("true"))
                    return true;
                if (TryTake("false"))
                    return false;
                throw Error("这里应该是 true 或 false");
            }

            public string[] StringArray()
            {
                Expect("new");
                TryTake("string");
                Expect("[");
                if (TryTake("0"))
                {
                    Expect("]");
                    return new string[0];
                }
                Expect("]");
                Expect("{");
                var list = new List<string>();
                while (!TryTake("}"))
                {
                    list.Add(String());
                    if (!TryTake(","))
                    {
                        Expect("}");
                        break;
                    }
                }
                return list.ToArray();
            }

            public string String()
            {
                Skip();
                var verbatim = Peek(0) == '@';
                if (verbatim)
                    _pos++;
                if (Peek(0) != '"')
                    throw Error("这里应该是字符串");
                _pos++;
                var sb = new StringBuilder();
                while (true)
                {
                    if (_pos >= _text.Length)
                        throw Error("字符串没有结束");
                    var c = _text[_pos++];
                    if (verbatim)
                    {
                        if (c != '"')
                            sb.Append(c);
                        else if (Peek(0) == '"')
                        {
                            sb.Append('"');
                            _pos++;
                        }
                        else
                            break;
                        continue;
                    }
                    if (c == '"')
                        break;
                    if (c == '\n' || c == '\r')
                        throw Error("字符串没有结束");
                    if (c != '\\')
                    {
                        sb.Append(c);
                        continue;
                    }
                    var e = _pos < _text.Length ? _text[_pos++] : '\0';
                    switch (e)
                    {
                        case '\\': sb.Append('\\'); break;
                        case '"': sb.Append('"'); break;
                        case '\'': sb.Append('\''); break;
                        case '0': sb.Append('\0'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (_pos + 4 > _text.Length || !int.TryParse(_text.Substring(_pos, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
                                throw Error("\\u 转义不对");
                            sb.Append((char)code);
                            _pos += 4;
                            break;
                        default: throw Error("不认识的转义 \\" + e);
                    }
                }
                // 字符串拼接（"a" + "b"）
                if (TryTake("+"))
                    sb.Append(String());
                return sb.ToString();
            }
        }
    }
}
