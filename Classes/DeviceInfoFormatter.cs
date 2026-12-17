using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;

namespace Kaenx.Konnect.Classes
{
    /// <summary>
    /// Reine Formatierungsfunktionen für die Geräteinformationen. Die Algorithmen und die
    /// deutschen Bezeichner sind 1:1 aus ETS6 (<c>Knx.Ets.HawkNET.dll</c>, Klasse
    /// <c>DeviceInfoTask</c>) übernommen, damit die Anzeige exakt den ETS-Referenzwerten
    /// entspricht.
    /// </summary>
    public static class DeviceInfoFormatter
    {
        #region Enum-Tabellen (ETS6 de-DE)
        public const string PeiTypeValues =
            "Kein Adapter\nUngültiger Adapter\n4 Eingänge, 1 LED\nType3\n2 Eingänge, 2 Ausgänge, 1 LED\nType5\n" +
            "3 Eingänge, 1 Ausgänge, 1 LED\nType7\n5 Eingänge\nType9\nSerial: FT1.2 / Ladbares Protokoll\nType11\n" +
            "Serial sync message Protokoll\nType13\nSerial sync data block Protokoll\nType15\n" +
            "Serial async message Protokoll\nProgrammierbare I/O\nType18\n4 Ausgänge, 1 LED\nDownload";

        public const string LoadStateValues =
            "Entladen\nGeladen\nLadend\nFehler\nEntladend\nLaden abschließend";

        public const string RunStateValues =
            "Gestoppt\nAktiv\nBereit\nBeendet";

        public const string RunErrorValues =
            "OK\nWarnungen\nFehler\nUnloaded";

        public const string RunErrorFlagValues =
            "Object Error\nStack Overflow\nEEPROM Error";

        public const string ProgrammingModeValues = "Aus\nEin";
        public const string SecurityModeValues = "Aus\nEin";
        public const string RfDeviceModeValues = "Ready\nMulti";
        public const string RfRetransmitterValues = "Kein Retransmitter\nIst Retransmitter";
        public const string ReConfigValues = "Kein Repeater\nRepeater vorhanden\nIst Repeater";

        public const string SecuritySeqLabel = "Sequenznummer";
        public const string SecurityCryptoLabel = "Kryptographische Fehler erkannt";
        public const string SecurityAccessLabel = "Zähler für Zugriffs- oder Rollenfehler";
        public const string SecurityOtherLabel = "Andere ({0})";
        #endregion

        /// <summary>ETS <c>FormatEnum</c>: 0-basierender Index in eine mit \n getrennte Tabelle.</summary>
        public static string FormatEnum(int index, string values)
        {
            if (values == null) return index.ToString(CultureInfo.InvariantCulture);
            string[] parts = values.Split('\n');
            if (index < 0 || index >= parts.Length) return index.ToString(CultureInfo.InvariantCulture);
            return parts[index].Replace("\r", "");
        }

        #region Rohdaten-Helfer (ETS Util)
        public static ushort MakeWord(byte lo, byte hi) => (ushort)((hi << 8) | lo);

        public static ushort ExtractWordBigEndian(byte[] data, int offset)
            => MakeWord(data[offset + 1], data[offset]);

        public static uint ExtractDWordBigEndian(byte[] data, int offset)
            => ((uint)ExtractWordBigEndian(data, offset) << 16) | ExtractWordBigEndian(data, offset + 2);

        public static ulong MakeQWord(uint lo, uint hi) => ((ulong)hi << 32) | lo;

        /// <summary>Uppercase-Hex ohne Trennzeichen (ETS <c>BufferAccess.FormatHex</c>).</summary>
        public static string FormatHex(byte[]? data) => data == null ? "" : Convert.ToHexString(data);

        /// <summary>Uppercase-Hex mit Trennzeichen (ETS nutzt '-' für die MAC-Adresse).</summary>
        public static string FormatHex(byte[]? data, char separator)
            => data == null ? "" : string.Join(separator, data.Select(b => b.ToString("X2")));
        #endregion

        #region Allgemein
        /// <summary>Physikalische Adresse als <c>Bereich.Linie.Gerät</c>.</summary>
        public static string FormatIndividualAddress(ushort address)
            => string.Format(CultureInfo.InvariantCulture, "{0}.{1}.{2}",
                (address & 0xF000) >> 12, (address & 0x0F00) >> 8, address & 0x00FF);

        /// <summary>Firmware-Version: dezimal, nicht BCD. <c>[Build] Major.Minor</c>.</summary>
        public static string FormatFirmwareVersion(ushort value)
            => string.Format(CultureInfo.InvariantCulture, "[{0}] {1}.{2}",
                (value >> 11) & 0x1F, (value >> 6) & 0x1F, value & 0x3F);

        /// <summary>Herstellerspezifische Rohdaten, ETS zeigt sie als <c>$</c> + Hex.</summary>
        public static string FormatRawData(byte[]? data)
        {
            if (data == null || data.Length == 0) return "0";
            return "$" + FormatHex(data);
        }

        /// <summary>Seriennummer: 6 Byte → <c>XXXX:XXXXXXXX</c>, sonst Rohdaten.</summary>
        public static string FormatSerialNumber(byte[]? data)
        {
            if (data != null && data.Length == 6)
                return string.Format(CultureInfo.InvariantCulture, "{0:X4}:{1:X8}",
                    ExtractWordBigEndian(data, 0), ExtractDWordBigEndian(data, 2));
            return FormatRawData(data);
        }

        /// <summary>
        /// Bestellnummer. ETS wertet ein Herstellerskript aus <c>knx_master.xml</c> aus
        /// (<c>OrderNumberFormattingScript</c>); ohne Skript bleibt die Rohdarstellung
        /// (<c>$</c> + Hex), wie in den Referenzberichten der Geräte ohne Skript.
        /// </summary>
        public static string FormatOrderNumber(byte[]? data, string? script)
        {
            if (data == null || data.Length == 0) return FormatRawData(data);
            if (string.IsNullOrWhiteSpace(script)) return FormatRawData(data);

            string header = "<OrderNumberFormattingScript>";
            string footer = "</OrderNumberFormattingScript>";
            int start = script.IndexOf(header, StringComparison.OrdinalIgnoreCase);
            int end = script.IndexOf(footer, StringComparison.OrdinalIgnoreCase);
            if (start < 0 || end <= start) return FormatRawData(data);

            string body = script.Substring(start + header.Length, end - start - header.Length);
            OrderNumberScriptResult? result = OrderNumberScriptEngine.Execute(body, data);
            if (result == null || result.DisplayOrderNumber == null) return FormatRawData(data);

            if (result.AppendRaw && result.DisplayOrderNumber.Length == 0)
                return FormatRawData(data);

            return result.DisplayOrderNumber;
        }

        /// <summary>
        /// Entfernt den von den Herstellerskripten angehängten Rohwert (<c>" ($…)"</c>).
        /// </summary>
        /// <remarks>
        /// Viele Skripte hängen am Ende den hexadezimalen Rohwert an, z. B.
        /// <c>BE-02230.02 - R5.3 ($303032323330FF020F53)</c>. ETS6 zeigt in der Geräteübersicht nur
        /// den lesbaren Teil; der Rohwert steht dort in der Datenspalte.
        /// </remarks>
        public static string StripOrderNumberRaw(string? orderNumber)
        {
            if (string.IsNullOrEmpty(orderNumber)) return string.Empty;

            string text = orderNumber.Trim();
            int index = text.LastIndexOf(" ($", StringComparison.Ordinal);
            if (index <= 0 || !text.EndsWith(')')) return text;

            return text[..index].Trim();
        }

        /// <summary>
        /// Ergebnis der Skriptauswertung. <see cref="DisplayOrderNumber"/> ist <c>null</c>, wenn das
        /// Skript <c>displayOrderNumber</c> nie gesetzt hat – ETS fällt dann auf die Rohdarstellung
        /// zurück.
        /// </summary>
        private sealed class OrderNumberScriptResult
        {
            public string? DisplayOrderNumber;
            public bool AppendRaw = true;
        }

        /// <summary>
        /// Winziger Auswerter für die JavaScript-Fragmente der KNX-Hersteller-Bestellnummernskripte.
        /// ETS6 führt sie in einer JS-Engine aus; hier genügen die in knx_master.xml tatsächlich
        /// vorkommenden Konstrukte: Variablen, <c>if</c>/<c>else if</c>/<c>else</c>, <c>for</c>,
        /// <c>while</c>, <c>+=</c>, <c>+</c>, Zahl-/String-Literale, Vergleichs- und
        /// Bitoperatoren sowie <c>String.fromCharCode</c>, <c>toString(16)</c>, <c>toUpperCase()</c>
        /// und <c>indexOf()</c>. Unbekannte Konstrukte führen zum Abbruch (Rohdarstellung), nie zu
        /// einer Exception.
        /// </summary>
        private static class OrderNumberScriptEngine
        {
            public static OrderNumberScriptResult? Execute(string script, byte[] raw)
            {
                try
                {
                    OrderNumberScriptScope scope = new OrderNumberScriptScope(raw);
                    foreach (string statement in SplitStatements(script))
                    {
                        if (!ExecuteStatement(statement, scope))
                            return null;
                    }

                    return new OrderNumberScriptResult
                    {
                        DisplayOrderNumber = scope.GetString("displayOrderNumber")
                    };
                }
                catch
                {
                    return null;
                }
            }

            private static IEnumerable<string> SplitStatements(string script) =>
                SplitTopLevelStatements(script);

            private static void AddStatement(List<string> statements, string text)
            {
                string trimmed = text.Trim();
                if (trimmed.Length > 0) statements.Add(trimmed);
            }

            /// <summary>
            /// Text in Anweisungen zerlegen. Ein <c>;</c> in <c>(...)</c>/<c>[...]</c>
            /// (z.B. im <c>for</c>-Kopf) trennt nicht, und ein <c>{...}</c>-Block bleibt bei seiner
            /// Kopfzeile. Ein <c>else</c> bleibt beim zugehörigen <c>if</c>.
            /// </summary>
            private static List<string> SplitTopLevelStatements(string block)
            {
                List<string> statements = new List<string>();
                StringBuilder current = new StringBuilder();
                int parens = 0;
                int braces = 0;
                char quote = '\0';

                for (int i = 0; i < block.Length; i++)
                {
                    char c = block[i];

                    if (quote != '\0')
                    {
                        current.Append(c);
                        if (c == quote) quote = '\0';
                        continue;
                    }

                    if (c == '\'' || c == '"')
                    {
                        quote = c;
                        current.Append(c);
                        continue;
                    }

                    if (c == '(' || c == '[') parens++;
                    else if (c == ')' || c == ']') { if (parens > 0) parens--; }

                    if (c == ';' && parens <= 0 && braces <= 0)
                    {
                        AddStatement(statements, current.ToString());
                        current.Clear();
                        continue;
                    }

                    current.Append(c);

                    if (c == '{') { braces++; continue; }

                    if (c == '}')
                    {
                        if (braces > 0) braces--;
                        if (braces > 0) continue;
                        if (StartsWithElse(block, i + 1)) continue;
                        AddStatement(statements, current.ToString());
                        current.Clear();
                    }
                }

                AddStatement(statements, current.ToString());
                return statements;
            }

            /// <summary>Steht an <paramref name="index"/> (nach Leerraum) ein <c>else</c>?</summary>
            private static bool StartsWithElse(string text, int index)
            {
                while (index < text.Length && char.IsWhiteSpace(text[index])) index++;
                if (index + 4 > text.Length) return false;
                return string.CompareOrdinal(text, index, "else", 0, 4) == 0 &&
                       (index + 4 == text.Length || !char.IsLetterOrDigit(text[index + 4]));
            }

            private static List<string> SplitChunks(string text) => SplitTopLevelStatements(text);

            /// <summary>
            /// <c>i++</c>, <c>++i</c>, <c>i--</c>, <c>i+=n</c> als Anweisung ausführen.
            /// </summary>
            private static bool TryExecuteIncrement(string statement, OrderNumberScriptScope scope)
            {
                string s = statement.Trim();
                if (s.Length == 0) return true;

                if (s.StartsWith("++", StringComparison.Ordinal) || s.StartsWith("--", StringComparison.Ordinal))
                {
                    string name = s.Substring(2).Trim();
                    if (!IsIdentifier(name)) return false;
                    scope.Set(name, OrderNumberScriptValue.FromNumber(
                        scope.Get(name).AsNumber() + (s[0] == '+' ? 1 : -1)));
                    return true;
                }

                string bare = s.EndsWith("++", StringComparison.Ordinal) || s.EndsWith("--", StringComparison.Ordinal)
                    ? s.Substring(0, s.Length - 2).Trim()
                    : null;
                if (bare != null)
                {
                    if (!IsIdentifier(bare)) return false;
                    scope.Set(bare, OrderNumberScriptValue.FromNumber(
                        scope.Get(bare).AsNumber() + (s[s.Length - 1] == '+' ? 1 : -1)));
                    return true;
                }

                int assign = IndexOfAssignment(s);
                if (assign > 1 && s[assign - 1] == '+')
                {
                    string name = s.Substring(0, assign - 1).Trim();
                    if (!IsIdentifier(name)) return false;
                    OrderNumberScriptValue addend = Evaluate(s.Substring(assign + 1), scope);
                    scope.Set(name, OrderNumberScriptValue.FromNumber(scope.Get(name).AsNumber() + addend.AsNumber()));
                    return true;
                }

                return false;
            }

            private static bool IsIdentifier(string name) =>
                name.Length > 0 && name.All(ch => char.IsLetterOrDigit(ch) || ch == '_');

            private static bool ExecuteStatement(string statement, OrderNumberScriptScope scope)
            {
                string s = statement;

                if (s.EndsWith(";", StringComparison.Ordinal)) s = s.Substring(0, s.Length - 1);
                s = s.Trim();
                if (s.Length == 0) return true;

                if (s.StartsWith("if", StringComparison.Ordinal) && s.Length > 2 && (s[2] == ' ' || s[2] == '('))
                    return ExecuteIf(s, scope);

                if (s.StartsWith("for", StringComparison.Ordinal) && s.Length > 3 && (s[3] == ' ' || s[3] == '('))
                    return ExecuteFor(s, scope);

                if (s.StartsWith("while", StringComparison.Ordinal) && s.Length > 5 && (s[5] == ' ' || s[5] == '('))
                    return ExecuteWhile(s, scope);

                if (s.StartsWith("var ", StringComparison.Ordinal))
                    s = s.Substring(4).Trim();

                // Zuweisung muss Vorrang vor ++/+= haben (sonst gilt "x = y++; " als Inkrement).
                int assign = IndexOfAssignment(s);
                if (assign < 0) return TryExecuteIncrement(s, scope);

                string name = s.Substring(0, assign).Trim();
                bool append = false;
                int valueStart = assign + 1;
                if (assign > 0 && s[assign - 1] == '+')
                {
                    append = true;
                    name = s.Substring(0, assign - 1).Trim();
                }

                if (name.Length == 0 || name.Any(ch => !char.IsLetterOrDigit(ch) && ch != '_' && ch != '.'))
                    return false;

                OrderNumberScriptValue value = Evaluate(s.Substring(valueStart), scope);
                if (append)
                {
                    OrderNumberScriptValue old = scope.TryGet(name, out OrderNumberScriptValue? existing)
                        ? existing!
                        : OrderNumberScriptValue.FromString("");

                    value = old.IsString || value.IsString
                        ? OrderNumberScriptValue.FromString(old.AsString() + value.AsString())
                        : OrderNumberScriptValue.FromNumber(old.AsNumber() + value.AsNumber());
                }

                scope.Set(name, value);
                return true;
            }

            private static int IndexOfAssignment(string s)
            {
                bool inQuote = false;
                char quote = '\0';
                for (int i = 0; i < s.Length; i++)
                {
                    char c = s[i];
                    if (inQuote)
                    {
                        if (c == quote) inQuote = false;
                        continue;
                    }
                    if (c == '\'' || c == '"') { inQuote = true; quote = c; continue; }

                    if (c != '=') continue;

                    bool prevEqual = i > 0 && s[i - 1] == '=';
                    bool prevNot = i > 0 && s[i - 1] == '!';
                    bool prevAngle = i > 0 && (s[i - 1] == '<' || s[i - 1] == '>');
                    bool nextEqual = i + 1 < s.Length && s[i + 1] == '=';

                    // "==", "===", "!=", "!==", "<=", ">=" sind Vergleiche.
                    if (prevEqual || prevNot || prevAngle || nextEqual) continue;

                    return i;
                }
                return -1;
            }

            private static bool ExecuteIf(string statement, OrderNumberScriptScope scope)
            {
                string rest = statement.Substring(2).Trim();
                if (!SplitCondition(rest, out string condition, out string body)) return false;

                // "else" gehört zum Rumpf, wird aber unabhängig von der Bedingung ausgewertet.
                string tail = body.TrimStart();
                string? elsePart = null;
                int closing = tail.StartsWith("{", StringComparison.Ordinal) ? FindClosingBrace(tail) : -1;
                if (closing > 0)
                {
                    string afterBody = tail.Substring(closing + 1).TrimStart();
                    if (afterBody.StartsWith("else", StringComparison.Ordinal)) elsePart = afterBody;
                }
                else
                {
                    int semi = tail.IndexOf(';');
                    if (semi >= 0)
                    {
                        string afterBody = tail.Substring(semi + 1).TrimStart();
                        if (afterBody.StartsWith("else", StringComparison.Ordinal)) elsePart = afterBody;
                    }
                }

                if (Evaluate(condition, scope).AsBool())
                    return closing > 0 ? ExecuteBlock(tail.Substring(0, closing + 1), scope) : ExecuteBody(body, scope);

                if (elsePart == null) return true;
                // Der Rumpf kann in SplitCondition am ersten ";" enden und den else-Zweig mitbringen.
                elsePart = elsePart.Substring(4).Trim();
                if (elsePart.Length == 0) return true;

                if (elsePart.StartsWith("if", StringComparison.Ordinal) && elsePart.Length > 2 && (elsePart[2] == ' ' || elsePart[2] == '('))
                    return ExecuteIf(elsePart, scope);

                return ExecuteBody(elsePart, scope);
            }

            private static int FindClosingBrace(string text)
            {
                int depth = 0;
                char quote = '\0';
                for (int i = 0; i < text.Length; i++)
                {
                    char c = text[i];
                    if (quote != '\0')
                    {
                        if (c == quote) quote = '\0';
                        continue;
                    }
                    if (c == '\'' || c == '"') { quote = c; continue; }
                    if (c == '{') depth++;
                    else if (c == '}')
                    {
                        depth--;
                        if (depth == 0) return i;
                    }
                }
                return -1;
            }

            /// <summary>
            /// Trennt <c>if</c>-Bedingung (mit oder ohne Klammern) vom Rest des Rumpfes.
            /// </summary>
            private static bool SplitCondition(string rest, out string condition, out string body)
            {
                condition = string.Empty;
                body = string.Empty;

                if (rest.StartsWith("(", StringComparison.Ordinal))
                {
                    int closing = FindClosingParenthesis(rest, 0);
                    if (closing < 0) return false;
                    condition = rest.Substring(1, closing - 1);
                    body = rest.Substring(closing + 1);
                    return true;
                }

                int brace = rest.IndexOf('{');
                if (brace < 0 && rest.IndexOf(';') >= 0) brace = rest.IndexOf(';');
                if (brace <= 0) return false;

                condition = rest.Substring(0, brace).Trim();
                body = rest.Substring(brace);
                return true;
            }

            /// <summary>
            /// Rumpf ausführen: entweder ein <c>{...}</c>-Block oder eine einzelne Anweisung
            /// (ggf. mit <c>else</c>-Zweig).
            /// </summary>
            private static bool ExecuteBody(string body, OrderNumberScriptScope scope)
            {
                string trimmed = body.Trim();
                while (trimmed.EndsWith(";", StringComparison.Ordinal))
                    trimmed = trimmed.Substring(0, trimmed.Length - 1).TrimEnd();

                if (trimmed.Length == 0) return true;

                if (trimmed.StartsWith("{", StringComparison.Ordinal))
                {
                    int closing = FindClosingBrace(trimmed);
                    if (closing < 0) return false;
                    return ExecuteBlock(trimmed.Substring(0, closing + 1), scope);
                }

                int semicolon = trimmed.IndexOf(';');
                string single = semicolon >= 0 ? trimmed.Substring(0, semicolon) : trimmed;
                return ExecuteStatement(single, scope);
            }

            private static bool ExecuteBlock(string block, OrderNumberScriptScope scope)
            {
                string trimmed = block.Trim();
                if (trimmed.StartsWith("{", StringComparison.Ordinal) && trimmed.EndsWith("}", StringComparison.Ordinal))
                    trimmed = trimmed.Substring(1, trimmed.Length - 2);

                foreach (string chunk in SplitChunks(trimmed))
                {
                    if (!ExecuteStatement(chunk, scope)) return false;
                }
                return true;
            }

            private static bool ExecuteFor(string statement, OrderNumberScriptScope scope)
            {
                int open = statement.IndexOf('(');
                if (open < 0) return false;
                int close = FindClosingParenthesis(statement, open);
                if (close < 0) return false;

                string header = statement.Substring(open + 1, close - open - 1);
                string body = statement.Substring(close + 1);

                string[] parts = header.Split(';');
                if (parts.Length != 3) return false;

                string init = parts[0].Trim();
                if (!ExecuteStatement(init + ";", scope)) return false;

                for (int guard = 0; guard < 10000; guard++)
                {
                    if (!Evaluate(parts[1], scope).AsBool()) break;
                    if (!ExecuteBody(body, scope)) return false;
                    if (!TryExecuteIncrement(parts[2].Trim(), scope) &&
                        !ExecuteStatement(parts[2].Trim() + ";", scope))
                        return false;
                }

                return true;
            }

            private static bool ExecuteWhile(string statement, OrderNumberScriptScope scope)
            {
                int open = statement.IndexOf('(');
                if (open < 0) return false;
                int close = FindClosingParenthesis(statement, open);
                if (close < 0) return false;

                string condition = statement.Substring(open + 1, close - open - 1);
                string body = statement.Substring(close + 1).Trim();

                for (int guard = 0; guard < 10000; guard++)
                {
                    if (!Evaluate(condition, scope).AsBool()) break;
                    if (!ExecuteBlock(body, scope)) return false;
                }

                return true;
            }

            private static int FindClosingParenthesis(string text, int open)
            {
                int depth = 0;
                char quote = '\0';
                for (int i = open; i < text.Length; i++)
                {
                    char c = text[i];
                    if (quote != '\0')
                    {
                        if (c == quote) quote = '\0';
                        continue;
                    }
                    if (c == '\'' || c == '"') { quote = c; continue; }
                    if (c == '(') depth++;
                    else if (c == ')')
                    {
                        depth--;
                        if (depth == 0) return i;
                    }
                }
                return -1;
            }

            private static OrderNumberScriptValue Evaluate(string expression, OrderNumberScriptScope scope)
            {
                string text = expression.Trim();
                if (text.Length == 0) return OrderNumberScriptValue.FromNumber(0);

                string[] logical = SplitTopLevel(text, "||");
                if (logical.Length > 1)
                {
                    foreach (string part in logical)
                        if (Evaluate(part, scope).AsBool()) return OrderNumberScriptValue.FromBool(true);
                    return OrderNumberScriptValue.FromBool(false);
                }

                logical = SplitTopLevel(text, "&&");
                if (logical.Length > 1)
                {
                    foreach (string part in logical)
                        if (!Evaluate(part, scope).AsBool()) return OrderNumberScriptValue.FromBool(false);
                    return OrderNumberScriptValue.FromBool(true);
                }

                foreach (string op in new[] { "===", "!==", "<=", ">=", "==", "!=", "<", ">" })
                {
                    string[] sides = SplitTopLevel(text, op);
                    if (sides.Length == 2)
                    {
                        OrderNumberScriptValue left = Evaluate(sides[0], scope);
                        OrderNumberScriptValue right = Evaluate(sides[1], scope);
                        return OrderNumberScriptValue.FromBool(Compare(left, right, op));
                    }
                }

                string[] additive = SplitTopLevel(text, "+");
                if (additive.Length > 1)
                {
                    StringBuilder sb = new StringBuilder();
                    bool numeric = true;
                    long sum = 0;

                    foreach (string part in additive)
                    {
                        OrderNumberScriptValue value = Evaluate(part, scope);
                        if (value.IsString)
                        {
                            numeric = false;
                            sb.Append(value.AsString());
                        }
                        else
                        {
                            sum += value.AsNumber();
                            sb.Append(value.AsString());
                        }
                    }

                    if (numeric) return OrderNumberScriptValue.FromNumber(sum);
                    return OrderNumberScriptValue.FromString(sb.ToString());
                }

                return EvaluatePrimary(text, scope);
            }

            private static bool Compare(OrderNumberScriptValue left, OrderNumberScriptValue right, string op)
            {
                if (left.IsString || right.IsString)
                {
                    string a = left.AsString();
                    string b = right.AsString();
                    switch (op)
                    {
                        case "===":
                        case "==": return a == b;
                        case "!==":
                        case "!=": return a != b;
                        case "<": return string.CompareOrdinal(a, b) < 0;
                        case ">": return string.CompareOrdinal(a, b) > 0;
                        case "<=": return string.CompareOrdinal(a, b) <= 0;
                        case ">=": return string.CompareOrdinal(a, b) >= 0;
                    }
                    return false;
                }

                long x = left.AsNumber();
                long y = right.AsNumber();
                switch (op)
                {
                    case "===":
                    case "==": return x == y;
                    case "!==":
                    case "!=": return x != y;
                    case "<": return x < y;
                    case ">": return x > y;
                    case "<=": return x <= y;
                    case ">=": return x >= y;
                }
                return false;
            }

            private static OrderNumberScriptValue EvaluatePrimary(string text, OrderNumberScriptScope scope)
            {
                string s = text.Trim();

                while (SurroundedByParentheses(s))
                    s = s.Substring(1, s.Length - 2).Trim();

                if (s.Length == 0) return OrderNumberScriptValue.FromNumber(0);

                if (s.StartsWith("String.fromCharCode", StringComparison.Ordinal))
                {
                    int open = s.IndexOf('(');
                    int close = FindClosingParenthesis(s, open);
                    if (open < 0 || close < 0) return OrderNumberScriptValue.FromString("");
                    string arg = s.Substring(open + 1, close - open - 1);
                    long code = Evaluate(arg, scope).AsNumber();
                    if (code < 0 || code > 0xFFFF) return OrderNumberScriptValue.FromString("");
                    return OrderNumberScriptValue.FromString(((char)code).ToString());
                }

                if (s[0] == '\'' || s[0] == '"')
                {
                    int end = s.IndexOf(s[0], 1);
                    if (end < 0) return OrderNumberScriptValue.FromString(s.Substring(1));
                    return OrderNumberScriptValue.FromString(s.Substring(1, end - 1));
                }

                if (s == "true") return OrderNumberScriptValue.FromBool(true);
                if (s == "false") return OrderNumberScriptValue.FromBool(false);

                if (s.Length > 2 && s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                {
                    if (long.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long hex))
                        return OrderNumberScriptValue.FromNumber(hex);
                }

                if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long number))
                    return OrderNumberScriptValue.FromNumber(number);

                // Methodenaufrufe: x.y(...)
                int paren = s.IndexOf('(');
                if (s.EndsWith(")", StringComparison.Ordinal) && paren > 0)
                {
                    string target = s.Substring(0, paren).Trim();
                    string args = s.Substring(paren + 1, s.Length - paren - 2).Trim();

                    int dot = target.LastIndexOf('.');
                    if (dot > 0)
                    {
                        string receiver = target.Substring(0, dot);
                        string methodName = target.Substring(dot + 1);

                        OrderNumberScriptValue receiverValue = Evaluate(receiver, scope);
                        switch (methodName)
                        {
                            case "toString":
                                if (args.Length == 0)
                                    return OrderNumberScriptValue.FromString(receiverValue.AsString());
                                if (args.Trim() == "16")
                                    return OrderNumberScriptValue.FromString(
                                        receiverValue.AsNumber().ToString("x", CultureInfo.InvariantCulture));
                                return OrderNumberScriptValue.FromString(receiverValue.AsString());
                            case "toUpperCase":
                                return OrderNumberScriptValue.FromString(receiverValue.AsString().ToUpperInvariant());
                            case "toLowerCase":
                                return OrderNumberScriptValue.FromString(receiverValue.AsString().ToLowerInvariant());
                            case "indexOf":
                                return OrderNumberScriptValue.FromNumber(
                                    receiverValue.AsString().IndexOf(Evaluate(args, scope).AsString(), StringComparison.Ordinal));
                            case "substring":
                            case "substr":
                            {
                                string[] range = SplitTopLevel(args, ",");
                                string value = receiverValue.AsString();
                                int from = range.Length > 0 ? (int)Evaluate(range[0], scope).AsNumber() : 0;
                                if (range.Length > 1)
                                {
                                    int to = (int)Evaluate(range[1], scope).AsNumber();
                                    if (methodName == "substring")
                                    {
                                        if (from < 0) from = 0;
                                        if (to > value.Length) to = value.Length;
                                        if (from > to) { int t = from; from = to; to = t; }
                                        return OrderNumberScriptValue.FromString(value.Substring(from, to - from));
                                    }
                                    return OrderNumberScriptValue.FromString(value.Substring(from, Math.Min(to, value.Length - from)));
                                }
                                return OrderNumberScriptValue.FromString(value.Substring(Math.Min(from, value.Length)));
                            }
                        }
                    }

                    return OrderNumberScriptValue.FromNumber(0);
                }

                // Indexzugriff: ausdruck[index]
                if (s.EndsWith("]", StringComparison.Ordinal))
                {
                    int bracket = FindOpeningBracket(s);
                    if (bracket > 0)
                    {
                        OrderNumberScriptValue target = Evaluate(s.Substring(0, bracket), scope);
                        long index = Evaluate(s.Substring(bracket + 1, s.Length - bracket - 2), scope).AsNumber();
                        return target.Index(index);
                    }
                }

                // Längenzugriff: ausdruck.length
                if (s.EndsWith(".length", StringComparison.Ordinal))
                {
                    string receiver = s.Substring(0, s.Length - ".length".Length);
                    return OrderNumberScriptValue.FromNumber(Evaluate(receiver, scope).Length);
                }

                // Bitoperatoren auf oberster Ebene. Achtung: nach dem Entfernen der
                // Klammern muss `s` ausgewertet werden, sonst gilt alles als "in Klammern".
                string[] bitwise = SplitTopLevel(s, "&");
                if (bitwise.Length == 2)
                    return OrderNumberScriptValue.FromNumber(
                        (long)ToInt32(Evaluate(bitwise[0], scope).AsNumber()) & (long)ToInt32(Evaluate(bitwise[1], scope).AsNumber()));

                bitwise = SplitTopLevel(s, "|");
                if (bitwise.Length == 2)
                    return OrderNumberScriptValue.FromNumber(
                        (long)ToInt32(Evaluate(bitwise[0], scope).AsNumber()) | (long)ToInt32(Evaluate(bitwise[1], scope).AsNumber()));

                bitwise = SplitTopLevel(s, ">>");
                if (bitwise.Length == 2)
                    return OrderNumberScriptValue.FromNumber(
                        ToInt32(Evaluate(bitwise[0], scope).AsNumber()) >> (int)Evaluate(bitwise[1], scope).AsNumber());

                bitwise = SplitTopLevel(s, "<<");
                if (bitwise.Length == 2)
                    return OrderNumberScriptValue.FromNumber(
                        ToInt32(Evaluate(bitwise[0], scope).AsNumber()) << (int)Evaluate(bitwise[1], scope).AsNumber());

                string[] multiplicative = SplitTopLevel(s, "%");
                if (multiplicative.Length == 2)
                {
                    long divisor = Evaluate(multiplicative[1], scope).AsNumber();
                    return OrderNumberScriptValue.FromNumber(divisor == 0 ? 0 : Evaluate(multiplicative[0], scope).AsNumber() % divisor);
                }

                multiplicative = SplitTopLevel(s, "*");
                if (multiplicative.Length == 2)
                    return OrderNumberScriptValue.FromNumber(
                        Evaluate(multiplicative[0], scope).AsNumber() * Evaluate(multiplicative[1], scope).AsNumber());

                multiplicative = SplitTopLevel(s, "/");
                if (multiplicative.Length == 2)
                {
                    long divisor = Evaluate(multiplicative[1], scope).AsNumber();
                    return OrderNumberScriptValue.FromNumber(divisor == 0 ? 0 : Evaluate(multiplicative[0], scope).AsNumber() / divisor);
                }

                multiplicative = SplitTopLevel(s, "-");
                if (multiplicative.Length == 2)
                    return OrderNumberScriptValue.FromNumber(
                        Evaluate(multiplicative[0], scope).AsNumber() - Evaluate(multiplicative[1], scope).AsNumber());

                string[] accessors = s.Split('.');
                return scope.Get(accessors[accessors.Length - 1]);
            }

            private static int ToInt32(long value) => unchecked((int)(uint)value);

            private static int FindOpeningBracket(string text)
            {
                int depth = 0;
                for (int i = text.Length - 1; i >= 0; i--)
                {
                    if (text[i] == ']') depth++;
                    else if (text[i] == '[')
                    {
                        depth--;
                        if (depth == 0) return i;
                    }
                }
                return -1;
            }

            private static bool SurroundedByParentheses(string text)
            {
                if (text.Length < 2 || text[0] != '(' || text[text.Length - 1] != ')') return false;

                int depth = 0;
                char quote = '\0';
                for (int i = 0; i < text.Length; i++)
                {
                    char c = text[i];
                    if (quote != '\0')
                    {
                        if (c == quote) quote = '\0';
                        continue;
                    }
                    if (c == '\'' || c == '"') { quote = c; continue; }
                    if (c == '(') depth++;
                    else if (c == ')')
                    {
                        depth--;
                        if (depth == 0) return i == text.Length - 1;
                    }
                }
                return false;
            }

            /// <summary>
            /// Zerlegt einen Ausdruck an einem Operator, ohne Klammern, Stringliterale oder
            /// Teilstrings eines längeren Operators zu verletzen (z.B. <c>&amp;&amp;</c> bei <c>&amp;</c>).
            /// </summary>
            private static string[] SplitTopLevel(string text, string op)
            {
                List<int> hits = new List<int>();
                int depth = 0;
                char quote = '\0';

                for (int i = 0; i <= text.Length - op.Length; i++)
                {
                    char c = text[i];

                    if (quote != '\0')
                    {
                        if (c == quote) quote = '\0';
                        continue;
                    }

                    if (c == '\'' || c == '"') { quote = c; continue; }
                    if (c == '(' || c == '[' || c == '{') { depth++; continue; }
                    if (c == ')' || c == ']' || c == '}') { depth--; continue; }
                    if (depth != 0) continue;

                    if (string.CompareOrdinal(text, i, op, 0, op.Length) != 0) continue;

                    // Längere Operatoren dürfen nicht als kürzere erkannt werden.
                    char before = i > 0 ? text[i - 1] : '\0';
                    char after = i + op.Length < text.Length ? text[i + op.Length] : '\0';

                    if (op == "+" && (after == '+' || after == '=')) continue;
                    if (op == "-" && after == '-') continue;
                    if (op == "<" && (after == '<' || after == '=' || before == '<')) continue;
                    if (op == ">" && (after == '>' || after == '=' || before == '>')) continue;
                    if (op == "&" && (before == '&' || after == '&')) continue;
                    if (op == "|" && (before == '|' || after == '|')) continue;
                    if (op == "=" && (before == '=' || before == '!' || before == '<' || before == '>')) continue;

                    hits.Add(i);
                    i += op.Length - 1;
                }

                if (hits.Count == 0) return new[] { text };

                // Reine Assoziativität: von rechts nach links aufteilen.
                List<string> parts = new List<string>();
                int previous = 0;
                foreach (int hit in hits)
                {
                    parts.Add(text.Substring(previous, hit - previous));
                    previous = hit + op.Length;
                }
                parts.Add(text.Substring(previous));
                return parts.ToArray();
            }
        }

        private sealed class OrderNumberScriptValue
        {
            private readonly string? _text;
            private readonly long _number;
            private readonly byte[]? _bytes;
            private readonly int _index;

            private OrderNumberScriptValue(string? text, long number, byte[]? bytes, int index, bool isString, bool isBool)
            {
                _text = text;
                _number = number;
                _bytes = bytes;
                _index = index;
                IsString = isString;
                IsBool = isBool;
            }

            public bool IsString { get; }
            public bool IsBool { get; }

            public static OrderNumberScriptValue FromString(string text) => new OrderNumberScriptValue(text, 0, null, 0, true, false);
            public static OrderNumberScriptValue FromNumber(long number) => new OrderNumberScriptValue(null, number, null, 0, false, false);
            public static OrderNumberScriptValue FromBool(bool value) => new OrderNumberScriptValue(null, value ? 1 : 0, null, 0, false, true);

            public static OrderNumberScriptValue FromBytes(byte[] bytes) => new OrderNumberScriptValue(null, 0, bytes, 0, false, false);
            public static OrderNumberScriptValue FromIndex(byte[] bytes, long index) => new OrderNumberScriptValue(null, 0, bytes, (int)index, false, false);

            public string AsString()
            {
                if (IsString) return _text ?? "";
                if (_bytes != null) return (_index >= 0 && _index < _bytes.Length) ? _bytes[_index].ToString(CultureInfo.InvariantCulture) : "undefined";
                if (IsBool) return _number != 0 ? "true" : "false";
                return _number.ToString(CultureInfo.InvariantCulture);
            }

            public long AsNumber()
            {
                if (IsString) return long.TryParse(_text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed) ? parsed : 0;
                if (_bytes != null) return (_index >= 0 && _index < _bytes.Length) ? _bytes[_index] : 0;
                return _number;
            }

            public bool AsBool() => _bytes != null || _number != 0;

            public long Length
            {
                get
                {
                    if (_bytes != null) return _bytes.Length;
                    if (IsString) return _text?.Length ?? 0;
                    return 0;
                }
            }

            public OrderNumberScriptValue Index(long index)
            {
                if (_bytes != null) return FromIndex(_bytes, index);
                if (IsString && _text != null && index >= 0 && index < _text.Length)
                    return FromString(_text[(int)index].ToString());
                return FromNumber(0);
            }
        }

        private sealed class OrderNumberScriptScope
        {
            private readonly Dictionary<string, OrderNumberScriptValue> _values =
                new Dictionary<string, OrderNumberScriptValue>(StringComparer.Ordinal);
            private readonly OrderNumberScriptValue _raw;

            public OrderNumberScriptScope(byte[] raw)
            {
                _raw = OrderNumberScriptValue.FromBytes(raw);
                _values["rawOrderNumber"] = _raw;
                _values["displayOrderNumber"] = OrderNumberScriptValue.FromString("");
            }

            private OrderNumberScriptScope(OrderNumberScriptValue raw, Dictionary<string, OrderNumberScriptValue> values)
            {
                _raw = raw;
                _values = values;
            }

            public OrderNumberScriptScope Child() =>
                new OrderNumberScriptScope(_raw, new Dictionary<string, OrderNumberScriptValue>(_values, StringComparer.Ordinal));

            public void Set(string name, OrderNumberScriptValue value) => _values[name] = value;

            public OrderNumberScriptValue Get(string name)
            {
                if (name.Length == 0) return OrderNumberScriptValue.FromNumber(0);
                return _values.TryGetValue(name, out OrderNumberScriptValue? value)
                    ? value
                    : OrderNumberScriptValue.FromNumber(0);
            }

            public bool TryGet(string name, out OrderNumberScriptValue? value) =>
                _values.TryGetValue(name, out value);

            public string? GetString(string name) =>
                _values.TryGetValue(name, out OrderNumberScriptValue? value) ? value.AsString() : null;
        }

        /// <summary>Busspannung aus dem ADC-Rohwert (Flavour <c>Voltage_Adc</c>).</summary>
        public static string? FormatBusVoltage(byte[]? data, string? flavour, int length)
        {
            if (flavour != "Voltage_Adc" || length != 2) return null;
            if (data == null || data.Length < 2) return null;

            int raw;
            if (data[1] != 0) raw = ExtractWordBigEndian(data, 0);
            else if (data[0] == 0) return null;
            else raw = data[0];

            double volt = 0.1 * Math.Floor(raw / 8.0 * 0.15 * 10.0 + 0.5);
            string text = volt.ToString("0.0", CultureInfo.GetCultureInfo("de-DE"));
            return text + "V (±0.5V)";
        }

        /// <summary>PEI-Typ aus dem ADC-Rohwert (Flavour <c>PeiType_Adc</c>).</summary>
        public static byte? FormatPeiTypeRaw(byte[]? data, string? flavour, int length)
        {
            if (data == null || data.Length == 0) return null;
            if (flavour == "PeiType_Prop" && length == 1) return data[0];
            if (flavour == "PeiType_Adc" && length == 2 && data.Length >= 2)
                return (byte)((10 * ExtractWordBigEndian(data, 0) + 513) / 1024);
            return null;
        }

        /// <summary>Ausführungsfehler. ETS negiert den Rohwert und listet die gesetzten Flags.</summary>
        public static string FormatRunError(byte value)
        {
            byte inverted = (byte)~value;
            if (inverted == 0x00) return FormatEnum(0, RunErrorValues) + " ($" + value.ToString("X2") + ")";
            if (inverted == 0xFF) return FormatEnum(3, RunErrorValues) + " ($" + value.ToString("X2") + ")";

            int index = (inverted & 0x14) != 0 ? 2 : (inverted & 0x08) != 0 ? 1 : 0;

            StringBuilder sb = new StringBuilder(FormatEnum(index, RunErrorValues));
            sb.Append(" ($").Append(value.ToString("X2")).Append(')');

            if ((inverted & 0x1C) != 0)
            {
                bool first = true;
                for (int flag = 0; flag < 3; flag++)
                {
                    if ((inverted & 0x1C & (16 >> flag)) == 0) continue;
                    sb.Append(first ? "" : ", ").Append(FormatEnum(flag, RunErrorFlagValues));
                    first = false;
                }
            }
            return sb.ToString();
        }

        public static string FormatProgrammingMode(bool active)
            => FormatEnum(active ? 1 : 0, ProgrammingModeValues);

        public static string FormatLoadState(byte value) => FormatEnum(value, LoadStateValues);

        public static string FormatRunState(byte value) => FormatEnum(value, RunStateValues);

        public static string FormatPeiType(byte value) => FormatEnum(value, PeiTypeValues);

        public static string FormatSecurityMode(byte value) => FormatEnum(value == 0 ? 0 : 1, SecurityModeValues);

        public static string FormatRfDeviceMode(byte value) => FormatEnum(value == 0 ? 0 : 1, RfDeviceModeValues);

        public static string FormatRfRetransmitter(byte value) => FormatEnum(value == 0 ? 0 : 1, RfRetransmitterValues);

        /// <summary>
        /// Re-Konfiguration. Nur für die RF-Variante (<c>ReConfig_Rf</c>) sinnvoll; ETS zeigt dort
        /// „Ist Retransmitter“, sofern der Rohwert ungleich 0 ist.
        /// </summary>
        public static string? FormatReConfig(byte value, string? flavour)
        {
            if (flavour == "ReConfig_Rf")
                return FormatEnum(value == 0 ? 0 : 1, RfRetransmitterValues);
            if (flavour == "ReConfig_Bcu1PL")
            {
                int masked = value & 0x14;
                int index = 0;
                if (masked > 4) index = 2;
                else if (masked == 4) index = 1;
                return FormatEnum(index, ReConfigValues);
            }
            return null;
        }
        #endregion

        #region IP
        public static string? FormatIpAddress(byte[]? data)
        {
            if (data == null || data.Length == 0) return null;
            if (data.Length == 4) return new IPAddress(data).ToString();
            if (data.Length == 16) return new IPAddress(data).ToString();
            return string.Join(".", data);
        }

        public static string? FormatMacAddress(byte[]? data)
            => data == null || data.Length == 0 ? null : FormatHex(data, '-');

        /// <summary>Zusätzliche physikalische Adressen, durch Leerzeichen getrennt.</summary>
        public static string? FormatAdditionalAddresses(IEnumerable<ushort> addresses)
        {
            List<string> list = addresses.Select(FormatIndividualAddress).ToList();
            return list.Count == 0 ? null : string.Join(" ", list);
        }

        /// <summary>Friendly Name: druckbare Zeichen bis zum ersten NUL, XML-Zeichen bereinigt.</summary>
        public static string? FormatFriendlyName(byte[]? data)
        {
            if (data == null || data.Length == 0) return null;
            string raw = Encoding.UTF8.GetString(data);
            int nul = raw.IndexOf('\0');
            if (nul >= 0) raw = raw.Substring(0, nul);
            string cleaned = new string(raw.Where(System.Xml.XmlConvert.IsXmlChar).ToArray());
            return cleaned.Length == 0 ? null : cleaned;
        }
        #endregion

        #region Applikationsprogramm
        /// <summary>
        /// Zerlegt eine Applikations-ID. 5 Byte: Hersteller(2) · Applikationsnummer(2) · Version(1);
        /// 4 Byte (BCU1): Hersteller(1) · Applikationsnummer(2) · Version(1).
        /// </summary>
        public static bool ParseApplicationId(byte[]? rawData, out ushort manufacturerId, out ushort applicationNumber, out byte applicationVersion)
        {
            manufacturerId = 0;
            applicationNumber = 0;
            applicationVersion = 9;

            if (rawData == null) return false;

            if (rawData.Length == 5)
            {
                manufacturerId = ExtractWordBigEndian(rawData, 0);
                applicationNumber = ExtractWordBigEndian(rawData, 2);
                applicationVersion = rawData[4];
                return true;
            }

            if (rawData.Length == 4)
            {
                manufacturerId = rawData[0];
                applicationNumber = ExtractWordBigEndian(rawData, 1);
                applicationVersion = rawData[3];
                return true;
            }

            return false;
        }

        /// <summary>
        /// Applikationsprogramm wie in ETS: Hersteller, Programmname, Programm-Kennung und
        /// <c>VMajor.Minor</c>. Unbekannte Hersteller erscheinen numerisch.
        /// </summary>
        public static string? FormatApplicationId(byte[]? rawData, string? manufacturerName, string? programName)
        {
            if (rawData == null || rawData.Length == 0) return null;

            if (!ParseApplicationId(rawData, out ushort manufacturerId, out ushort applicationNumber, out byte applicationVersion))
                return FormatRawData(rawData);

            string major = (applicationVersion >> 4).ToString(CultureInfo.InvariantCulture);
            string minor = (applicationVersion & 0x0F).ToString(CultureInfo.InvariantCulture);
            string manufacturer = string.IsNullOrWhiteSpace(manufacturerName)
                ? manufacturerId.ToString(CultureInfo.InvariantCulture)
                : manufacturerName!;

            if (!string.IsNullOrWhiteSpace(programName))
                return string.Format(CultureInfo.InvariantCulture, "{0} {1} V{2}.{3}",
                    manufacturer, programName, major, minor);

            return string.Format(CultureInfo.InvariantCulture, "{0} {1:D4} V{2}.{3}",
                manufacturer, applicationNumber, major, minor);
        }
        #endregion

        #region Sicherheit
        /// <summary>
        /// KNX-Secure-Fehlerzähler: Sequenznummer, kryptographische Fehler und Zugriffs-/Rollenfehler.
        /// ETS liest die drei Worte ab Offset 4/6/8 und lässt Nullzeilen weg.
        /// </summary>
        public static string? FormatSecurityCounters(byte[]? data)
        {
            if (data == null || data.Length < 10) return null;

            int seq = ExtractWordBigEndian(data, 4);
            int crypto = ExtractWordBigEndian(data, 6);
            int access = ExtractWordBigEndian(data, 8);

            List<string> lines = new List<string>();
            if (seq != 0) lines.Add(string.Format(CultureInfo.InvariantCulture, "{0}: {1}", SecuritySeqLabel, seq));
            if (crypto != 0) lines.Add(string.Format(CultureInfo.InvariantCulture, "{0}: {1}", SecurityCryptoLabel, crypto));
            if (access != 0) lines.Add(string.Format(CultureInfo.InvariantCulture, "{0}: {1}", SecurityAccessLabel, access));

            return lines.Count == 0 ? "" : string.Join(Environment.NewLine, lines);
        }

        /// <summary>Letzter KNX-Secure-Fehler: Fehlerart, Adresse des Absenders und Sequenznummer.</summary>
        public static string? FormatLastSecurityFailure(byte[]? data)
        {
            if (data == null || data.Length < 14) return null;

            ushort individualAddress = ExtractWordBigEndian(data, 2);
            ulong seqNo = MakeQWord(ExtractDWordBigEndian(data, 9), ExtractWordBigEndian(data, 7));
            byte type = data[13];

            string label = type switch
            {
                2 => SecurityCryptoLabel,
                4 => SecurityAccessLabel,
                _ => string.Format(CultureInfo.InvariantCulture, SecurityOtherLabel, type)
            };

            return string.Format(CultureInfo.InvariantCulture, "{0}: {1} SeqNo={2}",
                label, FormatIndividualAddress(individualAddress), seqNo);
        }
        #endregion
    }
}
