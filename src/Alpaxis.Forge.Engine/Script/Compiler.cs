using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System;

namespace Alpaxis.Forge.Engine.Script;

/// <summary>Whether a number lies in a script's range, with a ten thousandth of tolerance.</summary>
public static class Intervals
{
    private const double Slack = 0.0001;

    /// <summary>Kind 0 holds both ends, 1 only the low one, 2 only the high one, 3 neither (original 0x552B7C).</summary>
    public static bool Holds(int kind, double value, double low, double high)
    {
        double above = value - low, below = value - high;
        return kind switch
        {
            0 => above > -Slack && below < Slack,
            1 => above > -Slack && below < -Slack,
            2 => above > Slack && below < Slack,
            3 => above > Slack && below < -Slack,
            _ => false,
        };
    }
}

/// <summary>Scripts keep their line breaks as a section sign; these change between the two.</summary>
public static class LineMarks
{
    private const char Mark = '\u00A7';

    /// <summary>Original 0x54FA88.</summary>
    public static string ToLines(string text) => text.Replace(Mark.ToString(), "\n");

    /// <summary>Original 0x54FB5C.</summary>
    public static string ToWindowsLines(string text) => text.Replace(Mark.ToString(), "\r\n");

    /// <summary>Marks each ended line after trimming its end; an unended last line is kept as it is (original 0x54FC40).</summary>
    public static string FromLines(string text)
    {
        StringBuilder made = new();
        int start = 0;
        for (int end = text.IndexOf('\n'); end >= 0; start = end + 1, end = text.IndexOf('\n', start)) made.Append(TrimEnd(text[start..end])).Append(Mark);
        return made.Append(text, start, text.Length - start).ToString();
    }

    /// <summary>Turns each "#b" into a line break (original 0x54FEA8).</summary>
    public static string Breaks(string text)
    {
        for (int at = text.IndexOf("#b", System.StringComparison.Ordinal); at >= 0; at = text.IndexOf("#b", System.StringComparison.Ordinal)) text = text[..at] + "\n" + text[(at + 2)..];
        return text;
    }

    private static string TrimEnd(string line)
    {
        int length = line.Length;
        while (length > 0 && line[length - 1] <= ' ') length--;
        return line[..length];
    }
}

/// <summary>The colours scripts name by number, from dark red through blue, white, green and yellow to red again.</summary>
public static class NumberedColours
{
    private const int Otherwise = 0xFF;
    private static readonly int[] Table =
    {
        0x000040, 0x404080, 0x3E3E85, 0x3B3B8A, 0x39398F, 0x363694, 0x343499, 0x31319E, 0x2F2FA3, 0x2C2CA8,
        0x2929AD, 0x2727B2, 0x2424B7, 0x2222BC, 0x1F1FC2, 0x1D1DC7, 0x1A1ACC, 0x1818D1, 0x1515D6, 0x1212DB,
        0x1010E0, 0x0D0DE5, 0x0B0BEA, 0x0808EF, 0x0606F4, 0x0303F9, 0x0000FF, 0x0A0AFF, 0x1515FF, 0x1F1FFF,
        0x2A2AFF, 0x3535FF, 0x3F3FFF, 0x4A4AFF, 0x5555FF, 0x5F5FFF, 0x6A6AFF, 0x7474FF, 0x7F7FFF, 0x8A8AFF,
        0x9494FF, 0x9F9FFF, 0xAAAAFF, 0xB4B4FF, 0xBFBFFF, 0xC9C9FF, 0xD4D4FF, 0xDFDFFF, 0xE9E9FF, 0xF4F4FF,
        0xFFFFFF, 0xFFFFFF, 0xFFFFFF, 0xFFFFFF, 0xFFFFFF, 0xFFFFFF, 0xE6FFE6, 0xCDFFCD, 0xB3FFB3, 0x9AFF9A,
        0x80FF80, 0x80FF80, 0x8CFF74, 0x99FF67, 0xA6FF5A, 0xB2FF4D, 0xBFFF40, 0xCCFF34, 0xD8FF27, 0xE5FF1A,
        0xF2FF0D, 0xFFF700, 0xFFEE00, 0xFFE500, 0xFFDC00, 0xFFD400, 0xFFCB00, 0xFFC200, 0xFFB900, 0xFFB000,
        0xFFA800, 0xFF9F00, 0xFF9600, 0xFF8D00, 0xFF8400, 0xFF7C00, 0xFF7300, 0xFF6A00, 0xFF6100, 0xFF5800,
        0xFF5000, 0xFF4700, 0xFF3E00, 0xFF3500, 0xFF2C00, 0xFF2400, 0xFF1B00, 0xFF1200, 0xFF0900, 0xFF0000,
        0x00C4E0,
    };

    /// <summary>The colour of a number with blue in the high byte and red in the low, red for a number past the table (original 0x5608A4, read from the original's results for each number).</summary>
    public static int Colour(int number) => number >= 0 && number < Table.Length ? Table[number] : Otherwise;
}

/// <summary>Cutting the text of a command's parameters into its items.</summary>
public static class ParameterList
{
    /// <summary>Takes the parameters of a call by its signature from a place counted from one: S or R stands for a text parameter running to the next separator of the signature, any other signature character is a separator found outside brackets; nothing when a separator is missing or something stands where no parameter does (original 0x550AE4).</summary>
    public static List<(string Text, int Place)>? Arguments(string text, string signature, int start)
    {
        if (signature.Length == 0 || start <= 0) return null;
        while (start <= text.Length && text[start - 1] == ' ') start++;
        List<(string, int)> found = new();
        bool taking = false;
        for (int at = 0; at < signature.Length; at++)
        {
            char one = signature[at];
            if (one is 'S' or 'R')
            {
                taking = true;
                continue;
            }
            int end = ScriptScan.Outside(text, one, start);
            if (end == 0) return null;
            if (taking)
            {
                found.Add((text.Substring(start - 1, end - start), start));
                taking = false;
            }
            else if (Trim(text.Substring(start - 1, end - start)).Length > 0) return null;
            start = end + 1;
        }
        if (taking) found.Add((text[(start - 1)..], start));
        return found;
    }

    /// <summary>Items end at any of the separator characters; one starting with a double quote runs to the next double quote; each is trimmed and an empty unquoted one is left out (original 0x550FD0).</summary>
    public static List<string> Split(string text, string separators)
    {
        List<string> items = new();
        text = Trim(text);
        while (text.Length > 0)
        {
            bool quoted = text[0] == '"';
            if (quoted) text = text[1..];
            string ends = quoted ? "\"" : separators;
            int end = text.Length + 1;
            foreach (char one in ends)
            {
                int place = text.IndexOf(one) + 1;
                if (place > 0 && end > place) end = place;
            }
            if (end > 1 || quoted) items.Add(Trim(text[..(end - 1)]));
            text = end > text.Length ? "" : Trim(text[end..]);
        }
        return items;
    }

    private static string Trim(string value)
    {
        int start = 0, end = value.Length;
        while (start < end && value[start] <= ' ') start++;
        while (end > start && value[end - 1] <= ' ') end--;
        return value[start..end];
    }
}

/// <summary>The fixed word lists the statement compiler checks command parameters against, and the message each failed check gives (original 0x555650, parameter letters I, D, B, L and C).</summary>
public static class ParameterWords
{
    /// <summary>The items a command can name (letter I).</summary>
    public static readonly string[] Items = { "greenrupee", "bluerupee", "redrupee", "bombs", "darts", "heart", "glove1", "bow", "bomb", "shield", "sword", "fullheart", "superbomb", "battleaxe", "goldensword", "mirrorshield", "glove2", "lizardshield", "lizardsword", "goldrupee", "fireball", "fireblast", "nukeshot", "joltbomb", "spinattack" };

    /// <summary>The directions a command can name (letter D).</summary>
    public static readonly string[] Directions = { "up", "left", "down", "right" };

    /// <summary>The baddy kinds a command can name (letter B).</summary>
    public static readonly string[] Baddies = { "graysoldier", "bluesoldier", "redsoldier", "shootingsoldier", "swampsoldier", "frog", "octopus", "goldenwarrior", "lizardon", "dragon" };

    /// <summary>The throwable objects a command can name (letter L).</summary>
    public static readonly string[] Objects = { "bush", "sign", "vase", "stone", "blackstone", "bomb", "hotbomb", "superbomb", "joltbomb", "hotjoltbomb", "none" };

    /// <summary>What a command takes written for a message: its name and a word for each parameter, as "Expected format" shows it (original 0x55361C).</summary>
    public static string Usage(ScriptWord word)
    {
        if (word.Takes.Length <= 0) return word.Kind == 0 ? word.Name + "; (no params)" : "";
        string text = word.Name + " ";
        for (int at = 0; at < word.Takes.Length; at++)
        {
            text += word.Takes[at] switch
            {
                'B' => "baddyname",
                'C' => "colorname",
                'D' => "direction",
                'F' or 'Q' => "filename",
                'I' => "itemname",
                'L' => "carry objectname",
                'M' or 'S' => "string",
                'O' => "objectname",
                'R' => "real",
                _ => "",
            };
            if (at < word.Takes.Length - 1) text += ",";
        }
        return text + ";";
    }

    /// <summary>The index of a name in a list, case-sensitive as the original compares, or -1.</summary>
    public static int Find(string[] words, string name) => Array.IndexOf(words, name);

    /// <summary>The number a colour parameter gives: a colour name in any case, else a whole number, else -1 when neither reads.</summary>
    public static int Colour(string text) => TextCodes.Colour(text) is var named and >= 0 ? named : int.TryParse(text, out int number) ? number : -1;
}

/// <summary>Checks the text of an expression without compiling it and records the first mistake with its place and reach (original 0x55C2FC).</summary>
public sealed class ScriptChecker
{
    private static readonly ScriptWord[] FunctionWords = ScriptRegistry.Operations.Where(word => word.Group == 0x592204).ToArray();
    private static readonly ScriptWord[] Comparisons = ScriptRegistry.Operations.Where(word => word.Group == 0x592208).ToArray();

    /// <summary>The message of the first mistake found, empty when there is none.</summary>
    public string Message { get; private set; } = "";

    /// <summary>Where the mistake starts, counted from the start of the script.</summary>
    public int Place { get; private set; }

    /// <summary>How many characters the mistake reaches over.</summary>
    public int Length { get; private set; }

    /// <summary>Records a mistake from outside the checker, as the statement compiler does.</summary>
    public void Fail(string message, int place, int length) => (Message, Place, Length) = (message, place, length);

    /// <summary>Sets the place and reach a later mistake is reported at.</summary>
    public void Reach(int place, int length) => (Place, Length) = (place, length);

    /// <summary>Checks one expression that begins at the place.</summary>
    public void Check(string text, int place)
    {
        place += text.Length;
        text = text.TrimStart(Blank);
        place -= text.Length;
        text = text.Trim(Blank);
        if (Message.Length > 0) return;
        (Place, Length) = (place, text.Length);
        if (text.Length == 0) return;
        if (text[^1] == ';') text = text[..^1];
        if (text.Length == 0) return;
        if (text[0] == '{' && text[^1] == '}' && ScriptScan.Closer(text) == text.Length)
        {
            Items(text.Substring(1, text.Length - 2), place);
            return;
        }
        if (text[0] == '(' && text[^1] == ')' && ScriptScan.Closer(text) == text.Length)
        {
            Check(text.Substring(1, text.Length - 2), place + 1);
            return;
        }
        int question = ScriptScan.Outside(text, '?', 1);
        if (question > 0)
        {
            Condition(text, question, place);
            return;
        }
        foreach (string symbol in new[] { "||", "&&" })
        {
            int at = ScriptScan.Symbol(text, symbol, 1);
            if (at <= 0) continue;
            Both(text, at, 2, place);
            return;
        }
        int within = ScriptScan.Phrase(text, " in ", 1);
        if (within > 0)
        {
            Within(text, within, place);
            return;
        }
        if (ScriptScan.StartsWith(text, "!"))
        {
            Check(text[1..], place + 1);
            return;
        }
        foreach (ScriptWord comparison in Comparisons)
        {
            int at = ScriptScan.Symbol(text, comparison.Name, 1);
            if (at <= 0) continue;
            Both(text, at, comparison.Name.Length, place);
            return;
        }
        int plus = ScriptScan.LastOutside("+", text), minus = ScriptScan.LastOutside("-", text);
        if (plus > 0 || minus > 0)
        {
            int at = minus >= plus ? minus : plus;
            string before = text[..(at - 1)].Trim(Blank);
            if (before.Length == 0 || !Multiplying.Contains(before[^1]))
            {
                Both(text, at, 1, place);
                return;
            }
        }
        foreach (char symbol in Multiplying)
        {
            int at = ScriptScan.Outside(text, symbol, 1);
            if (at <= 0) continue;
            Both(text, at, 1, place);
            return;
        }
        Call(text, place);
    }

    private const string Multiplying = "*/%^";

    private static readonly char[] Blank = Enumerable.Range(0, 33).Select(value => (char)value).ToArray();

    private void Both(string text, int at, int width, int place)
    {
        Check(text[..(at - 1)], place);
        Check(text[(at - 1 + width)..], place + at - 1 + width);
    }

    private void Items(string inner, int place)
    {
        int offset = 1;
        while (true)
        {
            int comma = ScriptScan.Outside(inner, ',', 1);
            if (comma == 0) comma = inner.Length + 1;
            Check(inner[..(comma - 1)], place + offset);
            if (Message.Length > 0 || comma > inner.Length) return;
            inner = inner[comma..];
            offset += comma;
        }
    }

    private void Condition(string text, int question, int place)
    {
        string condition = text[..(question - 1)], rest = text[question..];
        int colon = ScriptScan.Outside(rest, ':', 1);
        if (colon == 0)
        {
            Message = ScriptErrors.Messages[2] + " a ? b : c";
            return;
        }
        Check(condition, place);
        int at = place + question;
        Check(rest[..(colon - 1)], at);
        Check(rest[colon..], at + colon);
    }

    private void Within(string text, int within, int place)
    {
        string left = text[..(within - 1)];
        if (ScriptScan.Outside(left, ',', 1) > 0) Check("{" + left + "}", place - 1);
        else Check(left, place);
        if (Message.Length > 0) return;
        string right = text[(within + 3)..];
        int start = right.Length + place + within + 3;
        right = right.TrimStart(Blank);
        start -= right.Length;
        right = right.Trim(Blank);
        int open = right.Length >= 3 ? "|<".IndexOf(right[0]) + 1 : 0, close = right.Length >= 3 ? "|>".IndexOf(right[^1]) + 1 : 0;
        if (open <= 0 || close <= 0)
        {
            Check(right, start);
            return;
        }
        List<(string Text, int Place)>? parts = ParameterList.Arguments(right.Substring(1, right.Length - 2), "S,S", 1);
        if (parts is null)
        {
            Message = ScriptErrors.Messages[2] + " a in " + "|<"[open - 1] + "b, c" + "|>"[close - 1];
            (Place, Length) = (start, right.Length);
            return;
        }
        Check(parts[0].Text, parts[0].Place + start);
        Check(parts[1].Text, parts[1].Place + start);
    }

    private void Call(string text, int place)
    {
        (List<(string Text, int Place)> items, ScriptError? error) = ScriptTokens.Split(text, place);
        if (error is { } found && Message.Length == 0) (Message, Place, Length) = (found.Message, found.Place, found.Length);
        if (Message.Length > 0 || items.Count == 0 || items[0].Text == "bombs" && items.Count == 1) return;
        int index = 0;
        while (index < FunctionWords.Length && FunctionWords[index].Name != items[0].Text) index++;
        if (index >= FunctionWords.Length)
        {
            if (items.Count == 4 && items[1].Text == "[" && items[3].Text == "]") Check(items[2].Text, items[2].Place + place - 1);
            else if (items.Count != 1) Message = ScriptErrors.Messages[2] + " var, var[i], obj[i].attr, function(a), function(a,b)";
            return;
        }
        for (; index < FunctionWords.Length && FunctionWords[index].Name == items[0].Text; index++)
        {
            ScriptWord word = FunctionWords[index];
            bool fits = word.Takes.Length + 1 == items.Count;
            for (int step = 1; fits && step <= word.Takes.Length; step++)
            {
                char shape = word.Takes[step - 1];
                string item = items[step].Text;
                if (shape == 'N' ? item != word.Text : "SR2N".IndexOf(shape) < 0 && item != shape.ToString()) fits = false;
            }
            for (int step = 1; fits && step <= word.Takes.Length && Message.Length == 0; step++)
                if (word.Takes[step - 1] is 'R' or '2') Check(items[step].Text, items[step].Place + place - 1);
            if (Message.Length > 0 || fits) return;
        }
        ScriptWord last = FunctionWords[index - 1];
        string form = items[0].Text + string.Concat(last.Takes.Select(shape => shape is '2' or 'R' or 'S' ? "val" : shape == 'N' ? ".attribute" : shape.ToString()));
        Message = ScriptErrors.Messages[2] + " " + form;
    }
}

/// <summary>Turning the text of a script expression into a tree of nodes, folding what is fixed on the way.</summary>
public sealed class ScriptCompiler
{
    private static readonly string[] Features = { "playerenters", "playertouchsme", "playertouchsother", "playerchats", "playerhurt", "playerdies", "playerlaysitem", "playerendsreading", "compusdied", "emoticon", "mousedown", "mouseup", "mousewheel", "exploded", "wasshot", "waspelt", "keypressed", "actionprojectile2" };
    private static readonly (string Name, double Value)[] Constants =
    {
        ("true", 1), ("false", 0), ("pi", BitConverter.Int64BitsToDouble(0x400921FB54442D18)), ("allstats", 2047), ("allfeatures", 65535), ("graalversion", BitConverter.Int64BitsToDouble(0x4001B020C49BA5E3)),
    };
    private const double Closeness = 0.0001;
    private readonly List<ScriptOperation> functions = new(), comparisons = new(), strings = new();
    private readonly Dictionary<string, ScriptOperation> named = new();
    private readonly ScriptOperation add, subtract, multiply, divide, modulo, power, query, either, both, not, inArray, thisVariable, levelVariable, thisFlag, playerFlag;
    private readonly ScriptOperation[] ranges = new ScriptOperation[4];

    public ScriptCompiler()
    {
        foreach (ScriptWord word in ScriptRegistry.Operations.Concat(ScriptRegistry.Functions))
        {
            ScriptOperation made = new(word.Name, word.Takes, word.Text, 0, word.Address, 0);
            if (word.Group == 0x592204) functions.Add(made);
            else if (word.Group == 0x592208) comparisons.Add(made);
            else if (word.Group == 0x59220C) strings.Add(made);
            named.TryAdd(word.Name, made);
        }
        (add, subtract, multiply, divide, modulo, power) = (named["add"], named["subtract"], named["multiply"], named["divide"], named["mod"], named["power"]);
        (query, either, both, not, inArray) = (named["query"], named["bool or"], named["bool and"], named["bool not"], named["in array"]);
        (thisVariable, levelVariable, thisFlag, playerFlag) = (named["this var"], named["level var"], named["isthisflagset"], named["isplayerflagset"]);
        for (int at = 0; at < ranges.Length; at++) ranges[at] = named["in range" + at];
    }

    /// <summary>Every operation and function the compiler can put in a node, for the runtime to install evaluators on.</summary>
    public IEnumerable<ScriptOperation> Operations => named.Values.Concat(functions).Concat(comparisons).Concat(strings).Distinct();

    /// <summary>The bits set by the events and features the compiled scripts use (the object's flags in the original).</summary>
    public int Flags { get; set; }

    /// <summary>Whether a name that is nothing else may be a variable of the level.</summary>
    public bool LevelVariables { get; set; }

    /// <summary>The last mistake found in a name with brackets, kept until another is found.</summary>
    public ScriptError? Error { get; private set; }

    /// <summary>Compiles the text; in an expression a lone name is a flag, otherwise it may be a number, an indexed or level variable (original 0x553C7C).</summary>
    public ScriptNode Parse(string text, bool inExpression)
    {
        ScriptNode node = new("", null, 0);
        text = Trim(text);
        if (text.Length > 0 && text[^1] == ';') text = Trim(text[..^1]);
        if (text.Length <= 0)
        {
            node.Text = "0";
            return node;
        }
        foreach ((string name, double value) in Constants)
            if (text == name)
            {
                node.Value = value;
                node.Text = text;
                return node;
            }
        if (text[0] == '{' && text[^1] == '}') return List(node, text[1..^1]);
        bool wrapped = false;
        while (text.Length > 0 && text[0] == '(' && text[^1] == ')' && ScriptScan.Closer(text) == text.Length)
        {
            text = Trim(text[1..^1]);
            wrapped = true;
        }
        return Finish(node, Compile(node, text, inExpression), wrapped);
    }

    private ScriptNode List(ScriptNode node, string inner)
    {
        node.Text = "{";
        node.Items = new List<ScriptNode>();
        node.IsList = true;
        while (true)
        {
            int comma = ScriptScan.Outside(inner, ',', 1);
            if (comma == 0) comma = inner.Length + 1;
            ScriptNode item = Parse(Copy(inner, 1, comma - 1), false);
            node.Items.Add(item);
            if (node.Items.Count > 1) node.Text += ",";
            node.Text += item.Text;
            if (comma > inner.Length) break;
            inner = inner[comma..];
        }
        node.Text += "}";
        return node;
    }

    private ScriptNode? Compile(ScriptNode node, string text, bool inExpression)
    {
        int at = ScriptScan.Outside(text, '?', 1);
        if (at > 0)
        {
            node.Operation = query;
            string head = Copy(text, 1, at - 1), rest = Copy(text, at + 1, text.Length - at);
            int colon = ScriptScan.Outside(rest, ':', 1);
            if (colon > 0)
            {
                node.Parts[0] = Parse(head, true);
                string yes = Copy(rest, 1, colon - 1);
                rest = rest[colon..];
                node.Parts[1] = Parse(yes, inExpression);
                node.Parts[2] = Parse(rest, inExpression);
            }
            else
            {
                node.Parts[0] = new ScriptNode("true", null, 1);
                node.Parts[1] = Parse(rest, inExpression);
                node.Parts[2] = null;
            }
            node.Text = node.Parts[0]!.Text + " ? " + node.Parts[1]!.Text;
            if (node.Parts[2] is { } no) node.Text += " : " + no.Text;
            return node;
        }
        if ((at = ScriptScan.Symbol(text, "||", 1)) > 0)
        {
            node.Operation = either;
            node.Parts[0] = Parse(Copy(text, 1, at - 1), true);
            node.Parts[1] = Parse(Copy(text, at + 2, text.Length - at - 1), true);
            node.Text = node.Parts[0]!.Text + " || " + node.Parts[1]!.Text;
            ScriptNode left = node.Parts[0]!, right = node.Parts[1]!;
            bool fixedLeft = left.IsConstant, fixedRight = right.IsConstant;
            if (fixedLeft && left.Value != 0 || fixedRight && right.Value != 0 || fixedLeft && fixedRight)
            {
                node.Operation = null;
                node.Value = left.Value != 0 || right.Value != 0 ? 1 : 0;
                node.Parts[0] = node.Parts[1] = null;
            }
            return node;
        }
        if ((at = ScriptScan.Symbol(text, "&&", 1)) > 0)
        {
            node.Operation = both;
            node.Parts[0] = Parse(Copy(text, 1, at - 1), true);
            node.Parts[1] = Parse(Copy(text, at + 2, text.Length - at - 1), true);
            node.Text = node.Parts[0]!.Text + " && " + node.Parts[1]!.Text;
            ScriptNode left = node.Parts[0]!, right = node.Parts[1]!;
            bool fixedLeft = left.IsConstant, fixedRight = right.IsConstant;
            if (fixedLeft && left.Value == 0 || fixedRight && right.Value == 0 || fixedLeft && fixedRight)
            {
                node.Operation = null;
                node.Value = left.Value != 0 && right.Value != 0 ? 1 : 0;
                node.Parts[0] = node.Parts[1] = null;
            }
            return node;
        }
        if ((at = ScriptScan.Phrase(text, " in ", 1)) > 0) return Containing(node, text, at);
        if (text.StartsWith('!'))
        {
            node.Operation = not;
            ScriptNode child = Parse(Copy(text, 2, text.Length - 1), true);
            node.Parts[0] = child;
            node.Text = "!" + child.Text;
            if (child.IsConstant)
            {
                node.Operation = null;
                node.Value = child.Value == 0 ? 1 : 0;
                node.Parts[0] = null;
            }
            return node;
        }
        for (int index = 0; index < comparisons.Count; index++)
        {
            ScriptOperation comparison = comparisons[index];
            if ((at = ScriptScan.Symbol(text, comparison.Name, 1)) <= 0) continue;
            node.Operation = comparison;
            string leftText = Copy(text, 1, at - 1), rightText = Copy(text, comparison.Name.Length + at, text.Length + 1 - (comparison.Name.Length + at));
            node.Parts[0] = Parse(leftText, false);
            node.Parts[1] = Parse(rightText, false);
            node.Text = node.Parts[0]!.Text + comparison.Name + node.Parts[1]!.Text;
            if (node.Parts[0]!.IsConstant && node.Parts[1]!.IsConstant)
            {
                double difference = node.Parts[0]!.Value - node.Parts[1]!.Value;
                node.Value = index switch
                {
                    0 or 9 => Math.Abs(difference) < Closeness ? 1 : 0,
                    1 or 6 => Math.Abs(difference) >= Closeness ? 1 : 0,
                    2 or 3 => difference < Closeness ? 1 : 0,
                    4 or 5 => difference > -Closeness ? 1 : 0,
                    7 => difference < -Closeness ? 1 : 0,
                    _ => difference > Closeness ? 1 : 0,
                };
                node.Operation = null;
                node.Parts[0] = node.Parts[1] = null;
            }
            return node;
        }
        int plus = ScriptScan.LastOutside("+", text), minus = ScriptScan.LastOutside("-", text);
        if (plus > 0 || minus > 0)
        {
            if (minus < plus) node.Operation = add;
            else
            {
                node.Operation = subtract;
                plus = minus;
            }
            string leftText = Copy(text, 1, plus - 1), trimmed = Trim(leftText);
            if (trimmed.Length == 0 || !"*/%^".Contains(trimmed[^1]))
            {
                node.Parts[0] = Parse(leftText, false);
                node.Parts[1] = Parse(Copy(text, plus + 1, text.Length - plus), false);
                node.Text = node.Parts[0]!.Text + (node.Operation == add ? "+" : "-") + node.Parts[1]!.Text;
                return node;
            }
        }
        ScriptOperation[] products = { multiply, divide, modulo, power };
        for (int index = 0; index < products.Length; index++)
        {
            char symbol = "*/%^"[index];
            if ((at = ScriptScan.LastOutside(symbol.ToString(), text)) <= 0) continue;
            node.Operation = products[index];
            string leftText = Copy(text, 1, at - 1), rightText = Copy(text, at + 1, text.Length - at);
            if (leftText.Length > 0 && rightText.Length > 0)
            {
                node.Parts[0] = Parse(leftText, false);
                node.Parts[1] = Parse(rightText, false);
                node.Text = node.Parts[0]!.Text + symbol + node.Parts[1]!.Text;
                return node;
            }
        }
        return Named(node, text, inExpression);
    }

    private ScriptNode Containing(ScriptNode node, string text, int at)
    {
        string before = Copy(text, 1, at - 1);
        if (ScriptScan.Outside(before, ',', 1) > 0) before = "{" + before + "}";
        ScriptNode element = Parse(before, false);
        node.Parts[0] = element;
        before = element.Text;
        if (element.Items is not null) before = Copy(before, 2, before.Length - 2);
        node.Text = before + " in ";
        string tail = Trim(Copy(text, at + 4, text.Length - at - 3));
        if (tail.Length >= 3)
        {
            int first = "|<".IndexOf(tail[0]) + 1, last = "|>".IndexOf(tail[^1]) + 1;
            if (first > 0 && last > 0)
            {
                node.Operation = ranges[(first - 1) * 2 + last - 1];
                if (ParameterList.Arguments(Copy(tail, 2, tail.Length - 2), "S,S", 1) is { } found)
                {
                    node.Parts[1] = Parse(found[0].Text, false);
                    node.Parts[2] = Parse(found[1].Text, false);
                    node.Text += tail[0] + node.Parts[1]!.Text + ", " + node.Parts[2]!.Text + tail[^1];
                    return node;
                }
            }
        }
        node.Operation = inArray;
        node.Parts[1] = Parse(tail, false);
        node.Text += node.Parts[1]!.Text;
        return node;
    }

    private ScriptNode? Named(ScriptNode node, string text, bool inExpression)
    {
        (List<(string Text, int Place)> tokens, ScriptError? problem) = ScriptTokens.Split(text, 1);
        if (problem is { } found) Error = found;
        if (tokens.Count == 0) return null;
        string name = tokens[0].Text;
        node.Text = name;
        if (!inExpression || name != "timeout" && !name.StartsWith("this.", StringComparison.Ordinal))
            foreach (ScriptOperation function in functions)
            {
                if (name != function.Name) continue;
                string signature = function.Alias;
                bool fits = signature.Length + 1 == tokens.Count;
                for (int at = 1; fits && at <= signature.Length; at++)
                {
                    char one = signature[at - 1];
                    if (one == 'N') fits = tokens[at].Text == function.Text;
                    else if ("SR2N".IndexOf(one) < 0) fits = tokens[at].Text == one.ToString();
                }
                if (!fits) continue;
                string built = name;
                int part = 0;
                for (int at = 1; at <= signature.Length; at++)
                {
                    char one = signature[at - 1];
                    if (one == 'N') built += function.Text;
                    else if (one is '2' or 'R' or 'S')
                    {
                        ScriptNode child = one == 'S' ? ParseString(tokens[at].Text) : Parse(tokens[at].Text, false);
                        node.Parts[part == 1 || one == '2' ? 1 : part == 2 ? 2 : part == 3 ? 3 : 0] = child;
                        built += child.Text;
                        part++;
                    }
                    else built += one;
                }
                node.Operation = function;
                node.Text = built;
                if (function.Name is "playersays" or "playersays2") Flags |= 8;
                return node;
            }
        if (inExpression)
        {
            bool own = text.StartsWith("this.", StringComparison.Ordinal);
            node.Operation = own ? thisFlag : playerFlag;
            node.Argument = own ? text[5..] : text;
            for (int at = 0; at < Features.Length; at++)
                if (text == Features[at]) Flags |= 1 << at;
            node.Text = text;
            return node;
        }
        ScriptNode? result = null;
        if (tokens.Count == 4 && tokens[1].Text == "[" && tokens[3].Text == "]")
        {
            text = tokens[0].Text;
            node.Parts[0] = Parse(tokens[2].Text, false);
            node.Text = tokens[0].Text + "[" + node.Parts[0]!.Text + "]";
        }
        if (text.StartsWith("this.", StringComparison.Ordinal))
        {
            text = text[5..];
            if (text.Length <= 0) return null;
            node.Operation = thisVariable;
            node.Argument = text;
            return node;
        }
        if (text.StartsWith("0x", StringComparison.Ordinal) && uint.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint hex))
        {
            node.Value = (int)hex;
            node.Operation = null;
            node.Text = ScriptNumber.Text(node.Value);
            result = node;
        }
        if (result is null && ScriptNumber.TryRead(text, out double number))
        {
            node.Value = number;
            node.Operation = null;
            node.Text = ScriptNumber.Text(number);
            result = node;
        }
        if (result is null && LevelVariables)
        {
            node.Operation = levelVariable;
            node.Argument = text;
            result = node;
        }
        return result;
    }

    /// <summary>Compiles text that holds #name(arguments)# calls between plain characters into a list of nodes, or the single node when there is only one (original 0x55E6CC).</summary>
    public ScriptNode ParseString(string text)
    {
        ScriptNode whole = new(text, strings[0], 0) { Items = new List<ScriptNode>() };
        string plain = "";
        for (int at = 1; at <= text.Length;)
        {
            char one = text[at - 1];
            at++;
            if (one != '#' || at > text.Length)
            {
                plain += one;
                continue;
            }
            ScriptNode? found = null;
            for (int index = 1; index < strings.Count && found is null; index++)
            {
                ScriptOperation function = strings[index];
                if (!ScriptScan.At(text, function.Name, at)) continue;
                int after = function.Name.Length + at;
                if (function.Alias.Length > 0)
                {
                    if (ParameterList.Arguments(text, function.Alias + "S", after) is not { } arguments) continue;
                    int end = arguments[^1].Place;
                    found = new ScriptNode(Copy(text, at - 1, end - at + 1), function, 0);
                    int part = 0;
                    foreach (char one2 in function.Alias)
                    {
                        if (one2 is not ('S' or 'R')) continue;
                        ScriptNode child = one2 == 'S' ? ParseString(arguments[part].Text) : Parse(arguments[part].Text, false);
                        found.Parts[part == 0 ? 0 : part == 1 ? 1 : part == 2 ? 2 : 3] = child;
                        part++;
                    }
                    at = end;
                }
                else
                {
                    found = new ScriptNode(Copy(text, at - 1, after - at + 1), function, 0);
                    at = after;
                }
            }
            if (found is not null)
            {
                if (plain.Length > 0)
                {
                    whole.Items!.Add(new ScriptNode(plain, strings[0], 0) { Argument = plain });
                    plain = "";
                }
                whole.Items!.Add(found);
            }
            else
            {
                plain += "#";
                if (text[at - 1] == '#') at++;
            }
        }
        if (whole.Items!.Count <= 0)
        {
            whole.Items = null;
            whole.Argument = plain;
            return whole;
        }
        whole.IsList = true;
        if (plain.Length > 0) whole.Items.Add(new ScriptNode(plain, strings[0], 0) { Argument = plain });
        return whole.Items.Count == 1 ? whole.Items[0] : whole;
    }

    private ScriptNode Finish(ScriptNode node, ScriptNode? result, bool wrapped)
    {
        if (wrapped) node.Text = "(" + node.Text + ")";
        result ??= new ScriptNode("0", null, 0);
        if (result.Parts[0] is { IsConstant: true } left && result.Parts[1] is { IsConstant: true } right && result.Operation is { } operation && (operation == add || operation == subtract || operation == multiply || operation == divide || operation == modulo || operation == power))
        {
            result.Value = operation == add ? ScriptMath.Add(left.Value, right.Value) : operation == subtract ? ScriptMath.Subtract(left.Value, right.Value) : operation == multiply ? ScriptMath.Multiply(left.Value, right.Value) : operation == divide ? (right.Value != 0 ? left.Value / right.Value : 0) : operation == modulo ? ScriptMath.Modulo(left.Value, right.Value) : ScriptMath.Power(left.Value, right.Value);
            result.Operation = null;
            result.Parts[0] = result.Parts[1] = null;
            result.Text = ScriptNumber.Text(result.Value);
        }
        return result;
    }

    private static string Copy(string text, int start, int count)
    {
        if (start < 1) start = 1;
        if (count <= 0 || start > text.Length) return "";
        return text.Substring(start - 1, Math.Min(count, text.Length - start + 1));
    }

    private static string Trim(string value)
    {
        int start = 0, end = value.Length;
        while (start < end && value[start] <= ' ') start++;
        while (end > start && value[end - 1] <= ' ') end--;
        return value[start..end];
    }
}

/// <summary>What a node of a compiled expression stands for: its name, two texts, a kind and the addresses of what evaluates and runs it in the original.</summary>
public sealed class ScriptOperation
{
    public ScriptOperation(string name, string alias, string text, int kind, int evaluator, int parameter)
    {
        (Name, Alias, Text, Kind, Evaluator, Parameter) = (name, alias, text, kind, evaluator, parameter);
    }

    public string Name { get; }
    public string Alias { get; }
    public string Text { get; }
    public int Kind { get; }

    /// <summary>The original's address of what evaluates the operation; zero for none (original 0x552CFC).</summary>
    public int Evaluator { get; }

    public int Parameter { get; }

    /// <summary>The original's address of what runs it as a command; zero for none.</summary>
    public int Runner { get; set; }

    /// <summary>What computes the number the operation stands for, set by the runtime; null for none.</summary>
    public System.Func<ScriptNode, double>? Evaluate { get; set; }

    /// <summary>What carries out an assignment to the operation, given the target and the value, set by the runtime; null for none.</summary>
    public System.Action<ScriptNode, ScriptNode>? Assign { get; set; }
}

/// <summary>A node of a compiled expression: the operation, its value when constant, and up to four parts (original 0x553294).</summary>
public sealed class ScriptNode
{
    public ScriptNode(string text, ScriptOperation? operation, double value)
    {
        (Text, Operation, Value) = (text, operation, value);
    }

    public string Text { get; set; }
    public ScriptOperation? Operation { get; set; }
    public double Value { get; set; }

    /// <summary>The text of what the node was made from, kept for parameters.</summary>
    public string Argument { get; set; } = "";

    public ScriptNode?[] Parts { get; } = new ScriptNode?[4];

    /// <summary>The nodes of a list written between braces.</summary>
    public List<ScriptNode>? Items { get; set; }

    public bool IsList { get; set; }

    /// <summary>Whether the value is fixed: no operation, or one with nothing to evaluate and nothing to run (original 0x5533C8).</summary>
    public bool IsConstant => Operation is null || Operation is { Evaluator: 0, Runner: 0 };
}

/// <summary>Finding things in script text, counting places from one with zero for none.</summary>
public static class ScriptScan
{
    /// <summary>The characters that end a word (the text at 0x49A33C).</summary>
    public static readonly string Separators = ".,;:-_><|!\"" + (char)0xA7 + "$%&/\\()=?`" + (char)0xB4 + "{[]}+*~#'^ ";

    /// <summary>Replaces each occurrence of the word that begins the text or follows a separator; one that follows any other character is kept (the original's second test, on what follows, never applies) (original 0x54FD38).</summary>
    public static string ReplaceWord(string text, string word, string replacement)
    {
        System.Text.StringBuilder result = new();
        while (word.Length > 0 && text.IndexOf(word, StringComparison.Ordinal) is var at and >= 0)
        {
            bool separated = at == 0 || Separators.Contains(text[at - 1]);
            result.Append(text, 0, at).Append(separated ? replacement : word);
            text = text[(at + word.Length)..];
        }
        return result.Append(text).ToString();
    }

    /// <summary>Original 0x54FF70.</summary>
    public static bool StartsWith(string text, string prefix) => text.StartsWith(prefix, StringComparison.Ordinal);

    /// <summary>Whether the part stands at the place (original 0x54FFFC).</summary>
    public static bool At(string text, string part, int place) => place > 0 && text.Length + 1 >= place + part.Length && string.CompareOrdinal(text, place - 1, part, 0, part.Length) == 0;

    /// <summary>The next occurrence of the character from the place on (original 0x5509AC).</summary>
    public static int Next(string text, char wanted, int place) => place > 0 && place <= text.Length ? text.IndexOf(wanted, place - 1) + 1 : 0;

    /// <summary>The place just after the bracket closing the one at the place, or zero when it is never closed (original 0x550508).</summary>
    public static int PastClosing(string text, int place)
    {
        char open = text[place - 1], close = Closing(open);
        int depth = 1;
        place++;
        while (depth > 0 && text.Length >= place)
        {
            if (text[place - 1] == open) depth++;
            else if (text[place - 1] == close) depth--;
            place++;
        }
        return depth == 0 ? place : 0;
    }

    /// <summary>The next occurrence of the character outside any brackets (original 0x5505AC).</summary>
    public static int Outside(string text, char wanted, int place)
    {
        while (place > 0 && text.Length >= place)
        {
            if (text[place - 1] == wanted) return place;
            int past = Opens(text[place - 1]) ? PastClosing(text, place) : 0;
            place = past > 0 ? past : place + 1;
        }
        return 0;
    }

    /// <summary>The same for a symbol of one or two characters; an unclosed bracket ends the search for two (original 0x550644).</summary>
    public static int Symbol(string text, string symbol, int place)
    {
        if (symbol.Length == 1) return Outside(text, symbol[0], place);
        while (place > 0 && symbol.Length >= 2 && text.Length - 1 >= place)
        {
            char here = text[place - 1];
            if (here == symbol[0] && text[place] == symbol[1]) return place;
            if (!Opens(here)) place++;
            else if ((place = PastClosing(text, place)) <= 0) break;
        }
        return 0;
    }

    /// <summary>The place of the last occurrence of the needle that is outside round and square brackets, or zero; an unclosed bracket ends the search (original 0x550810).</summary>
    public static int LastOutside(string needle, string text)
    {
        int result = 0, offset = 1;
        while (true)
        {
            int found = text.IndexOf(needle, StringComparison.Ordinal) + 1, round = text.IndexOf('(') + 1, square = text.IndexOf('[') + 1;
            if (square > 0 && (round > square || round == 0)) round = square;
            if (found == 0) return result;
            if (round == 0 || round > found)
            {
                result = offset + found - 1;
                int past = needle.Length + found - 1;
                text = past >= text.Length ? "" : text[past..];
                offset += past;
                continue;
            }
            text = text[(round - 1)..];
            offset += round - 1;
            int close = Closer(text);
            if (close <= 0) return result;
            text = text[close..];
            offset += close;
        }
    }

    /// <summary>The place of the bracket closing the one the text starts with, or zero (original 0x550A20).</summary>
    public static int Closer(string text)
    {
        if (text.Length == 0) return 0;
        char open = text[0], close = Closing(open);
        int depth = 1, place = 1;
        do
        {
            int opening = Next(text, open, place + 1), closing = Next(text, close, place + 1);
            if (opening > 0 && (closing == 0 || closing > opening)) (depth, place) = (depth + 1, opening);
            else if (closing > 0) (depth, place) = (depth - 1, closing);
            else break;
        }
        while (depth > 0);
        return depth == 0 ? place : 0;
    }

    /// <summary>The next occurrence of a whole piece of text outside any brackets (original 0x550730).</summary>
    public static int Phrase(string text, string phrase, int place)
    {
        while (place > 0 && place <= text.Length - phrase.Length + 1)
        {
            if (string.CompareOrdinal(text, place - 1, phrase, 0, phrase.Length) == 0) return place;
            if (!Opens(text[place - 1])) place++;
            else if ((place = PastClosing(text, place)) <= 0) break;
        }
        return 0;
    }

    /// <summary>The name without its folders, in lower case (original 0x56B0D4, 0x586804).</summary>
    public static string FileName(string path) => string.Create(path.Length - path.LastIndexOfAny(new[] { '/', '\\' }) - 1, path, (made, from) =>
    {
        for (int at = 0; at < made.Length; at++)
        {
            char value = from[from.Length - made.Length + at];
            made[at] = value is >= 'A' and <= 'Z' ? (char)(value + 32) : value;
        }
    });

    /// <summary>What stands between the first opening parenthesis and the next closing one, or nothing (original 0x55AA3C).</summary>
    public static string Argument(string text)
    {
        int open = text.IndexOf('('), close = open < 0 ? -1 : text.IndexOf(')', open + 1);
        return close < 0 ? "" : text[(open + 1)..close];
    }

    private static bool Opens(char value) => value is '(' or '[' or '{';

    private static char Closing(char open) => open == '(' ? ')' : open == '[' ? ']' : '}';
}

/// <summary>Preparing script text and cutting it into statements. Lines are ended by section signs.</summary>
public static class ScriptSource
{
    private const char LineEnd = (char)0xA7;

    private enum State
    {
        Code,
        Slash,
        Block,
        Star,
        Line,
        Closed,
    }

    /// <summary>Drops comments and line ends, keeping "://", and puts a semicolon after a closing brace that has neither one nor a comma (original 0x550094).</summary>
    public static string Strip(string text)
    {
        StringBuilder made = new();
        State state = State.Code;
        for (int at = 0; at < text.Length;)
        {
            char value = text[at];
            switch (state)
            {
                case State.Code:
                    if (value == '/') state = State.Slash;
                    else if (value != LineEnd) made.Append(value);
                    if (value == '}') state = State.Closed;
                    at++;
                    break;
                case State.Slash:
                    if (value == '*') (state, at) = (State.Block, at + 1);
                    else if (value == '/' && (at < 2 || text[at - 2] != ':')) (state, at) = (State.Line, at + 1);
                    else
                    {
                        made.Append('/');
                        state = State.Code;
                    }
                    break;
                case State.Block:
                    if (value == '*') state = State.Star;
                    at++;
                    break;
                case State.Star:
                    if (value == '/') (state, at) = (State.Code, at + 1);
                    else state = State.Block;
                    break;
                case State.Line:
                    if (value == LineEnd) state = State.Code;
                    else at++;
                    break;
                default:
                    if (value == ' ') at++;
                    else
                    {
                        if (value is not (',' or ';')) made.Append(';');
                        state = State.Code;
                    }
                    break;
            }
        }
        if (state == State.Closed) made.Append(';');
        return made.ToString();
    }

    /// <summary>The place in the script as written of the character that stands at a place (from one) in the text made by cutting out comments and line marks and closing blocks with a semicolon, or zero when the made text is not that long (original 0x550280).</summary>
    public static int OriginalPlace(string text, int place)
    {
        StringBuilder made = new();
        int cut = 0, state = 0, at = 1;
        while (at <= text.Length)
        {
            char value = text[at - 1];
            switch (state)
            {
                case 0:
                    if (value == '/') (state, at) = (1, at + 1);
                    else if (value == LineEnd) (cut, at) = (cut + 1, at + 1);
                    else
                    {
                        if (made.Length + 1 == place) return cut + at;
                        made.Append(value);
                        if (value == '}') state = 5;
                        at++;
                    }
                    break;
                case 1:
                    if (value == '*') (state, at) = (2, at + 1);
                    else if (value == '/')
                    {
                        if (at >= 3 && text[at - 3] == ':')
                        {
                            if (made.Length + 1 == place) return cut + at;
                            made.Append(value);
                            (state, at) = (0, at + 1);
                        }
                        else (state, at) = (4, at + 1);
                    }
                    else
                    {
                        if (made.Length + 1 == place) return cut + at;
                        made.Append('/');
                        state = 0;
                    }
                    break;
                case 2:
                    if (value == '*') state = 3;
                    at++;
                    break;
                case 3:
                    if (value == '/') (state, at) = (0, at + 1);
                    else state = 2;
                    break;
                case 4:
                    if (value == LineEnd) state = 0;
                    else at++;
                    break;
                default:
                    if (value == ' ') at++;
                    else if (value is ',' or ';') state = 0;
                    else
                    {
                        if (made.Length + 1 == place) return cut + at;
                        made.Append(';');
                        state = 0;
                    }
                    break;
            }
        }
        return state == 5 && made.Length + 1 == place ? cut + at : 0;
    }

    /// <summary>Hands over each statement between semicolons outside brackets with its place, until told to stop (original 0x553B78).</summary>
    public static void Statements(string text, int place, Func<string, int, bool> take)
    {
        for (int from = 1; from <= text.Length;)
        {
            int end = ScriptScan.Outside(text, ';', from);
            if (end == 0)
            {
                take(text[(from - 1)..], place + from - 1);
                return;
            }
            if (!take(text.Substring(from - 1, end - from), place + from - 1)) return;
            from = end + 1;
        }
    }
}

/// <summary>What a compiled statement is: a script command or a marker the compiler adds.</summary>
public enum StatementType
{
    /// <summary>A command the script wrote, or a call of a user function.</summary>
    Command,
    /// <summary>The jump that closes a block (original word 0x591068).</summary>
    Jump,
    /// <summary>The end of a user function (original word 0x59106C).</summary>
    FunctionEnd,
    /// <summary>An assignment (original word 0x591070).</summary>
    Assign,
    /// <summary>An if clause (original word 0x591074).</summary>
    If,
    /// <summary>The end of an if clause's body (original word 0x591078).</summary>
    IfEnd,
    /// <summary>A for loop (original word 0x59107C).</summary>
    For,
    /// <summary>A while loop (original word 0x591080).</summary>
    While,
}

/// <summary>One compiled statement of a script: its kind, the text it shows, how deep in braces it sits, where it jumps to, and the expressions and strings its parameters compiled to (original 0x553488 and 0x5535C4).</summary>
public sealed class ScriptStatement
{
    /// <summary>The expression parameters, filled in order (original fields +0x20 to +0x3C).</summary>
    public ScriptNode?[] Expressions { get; } = new ScriptNode?[8];

    /// <summary>The string parameters, filled in order (original fields +0x40 to +0x48).</summary>
    public ScriptNode?[] Strings { get; } = new ScriptNode?[3];

    /// <summary>The text the statement shows.</summary>
    public string Text { get; private set; }

    /// <summary>What the statement is: a command, or one of the markers the compiler adds (original globals 0x591068 to 0x591080).</summary>
    public StatementType Type { get; set; }

    /// <summary>How many braces deep the statement sits.</summary>
    public int Depth { get; set; }

    /// <summary>Where a loop continues after its body (original field +0x1C).</summary>
    public int Continue { get; set; }

    /// <summary>The name of the user function the statement defines, empty for any other (original fields +0x12 and +0x58).</summary>
    public string FunctionName { get; set; } = "";

    /// <summary>True for the statement a function can be entered at (original field +0x10).</summary>
    public bool IsEntry { get; set; }

    /// <summary>The user function the statement calls, empty for any other (original field +0x54).</summary>
    public string CallName { get; set; } = "";

    /// <summary>The index of the statement a jump goes to, or -1.</summary>
    public int Target { get; set; } = -1;

    /// <summary>The number a named parameter stood for (original field +0x4C).</summary>
    public double Value { get; set; }

    /// <summary>The word the statement was made for, null for a bare marker.</summary>
    public ScriptWord? Command { get; init; }

    /// <summary>Makes a statement of a type with its text and depth.</summary>
    public ScriptStatement(StatementType type, string text, int depth) => (Type, Text, Depth) = (type, text, depth);

    /// <summary>Replaces the shown text, as the original does unless the compiler only checks (original 0x5535C4).</summary>
    public void Show(string text) => Text = text;

    /// <summary>Appends to the shown text.</summary>
    public void Append(string text) => Text += text;

    /// <summary>Stores a compiled expression in the next free expression slot and appends its text.</summary>
    public int AddExpression(int counter, ScriptNode node)
    {
        Expressions[Math.Min(counter, 7)] = node;
        Append(node.Text);
        return counter + 1;
    }

    /// <summary>Stores a compiled string expression in a slot, the third taking every later one.</summary>
    public int AddString(int counter, ScriptNode node)
    {
        Strings[Math.Min(counter, 2)] = node;
        return counter + 1;
    }
}

/// <summary>Turns the statements of a script into compiled statements, or only checks them and records the first mistake (original 0x555650 and what it calls).</summary>
public sealed class ScriptStatementCompiler
{
    private static readonly string[] AssignmentSymbols = { "+=", "-=", "*=", "/=", "++", "--", ":=", "=" };

    private static readonly char[] Blank = Enumerable.Range(0, 33).Select(value => (char)value).ToArray();

    /// <summary>The statements compiled so far.</summary>
    public List<ScriptStatement> Statements { get; } = new();

    /// <summary>The expressions' compiler.</summary>
    public ScriptCompiler Expressions { get; } = new();

    /// <summary>The mistake recorder, shared with the expression checks.</summary>
    public ScriptChecker Checker { get; } = new();

    /// <summary>True when the text is only checked and no statements are made (original global 0x5921C4).</summary>
    public bool CheckOnly { get; init; }

    /// <summary>How many braces deep the statements being compiled sit (original global 0x59223C).</summary>
    public int Depth { get; set; }

    /// <summary>True right after an if clause, when an else may follow (original global 0x592238).</summary>
    public bool ElseAllowed { get; set; }

    /// <summary>The user functions the script defines, each with the index of its first statement, or its place when only checking (original list 0x59A49C).</summary>
    public List<(string Name, int Where)> Functions { get; } = new();

    /// <summary>The user functions the script calls, with the place of each call, kept when only checking (original list 0x59A4A0).</summary>
    public List<(string Name, int Place)> Calls { get; } = new();

    /// <summary>Whether a file a command names can be found; the original asks its file table.</summary>
    public Func<string, bool> FileKnown { get; init; } = _ => true;

    /// <summary>True when the files commands name are not looked for (original global 0x592774).</summary>
    public bool SkipFileTest { get; init; }

    /// <summary>The names of the objects of the level being edited, for commands that name one.</summary>
    public IReadOnlyList<string> ObjectNames { get; init; } = Array.Empty<string>();

    /// <summary>The indexes of the statements the script can be entered at (original list at field +8 of the compiler).</summary>
    public List<int> EntryPoints { get; } = new();

    /// <summary>Compiles a whole script: strips it, compiles its statements, joins calls to the functions they name and marks the entry points (original 0x553980).</summary>
    public void Compile(string script)
    {
        Depth = 0;
        Functions.Clear();
        Calls.Clear();
        Block(ScriptSource.Strip(script), 1);
        if (CheckOnly && Checker.Message.Length > 0) return;
        Link();
        foreach (int entry in EntryPoints)
            if (entry >= 0 && entry < Statements.Count) Statements[entry].IsEntry = true;
    }

    /// <summary>Points each call at the function it names and each closing jump at where the jump it lands on goes; when only checking, reports a call of a function the script does not define (original 0x557874).</summary>
    public void Link()
    {
        if (!CheckOnly)
        {
            foreach (ScriptStatement call in Statements.Where(statement => statement.CallName.Length > 0))
            {
                int index = Functions.FindIndex(function => function.Name == call.CallName);
                if (index >= 0) call.Target = Functions[index].Where;
            }
            for (int index = Statements.Count - 1; index >= 0; index--)
            {
                ScriptStatement jump = Statements[index];
                if (jump.Type != StatementType.Jump || jump.Depth != 0 || jump.Target < 0 || Statements.Count <= jump.Target) continue;
                ScriptStatement landing = Statements[jump.Target];
                if (landing.Type == StatementType.Jump) jump.Target = landing.Target;
            }
            return;
        }
        foreach ((string name, int place) in Calls)
        {
            if (Functions.Any(function => function.Name == name)) continue;
            Checker.Fail(ScriptErrors.Messages[19] + ": " + name, place, name.Length);
        }
    }

    /// <summary>Compiles every statement of a block of text, stopping at the first mistake when only checking (original 0x553B78).</summary>
    public void Block(string text, int place) => ScriptSource.Statements(text, place, (statement, at) =>
    {
        Statement(statement, at);
        return !(Checker.Message.Length > 0 && CheckOnly);
    });

    /// <summary>Compiles one statement that begins at the place (original 0x555650).</summary>
    public void Statement(string text, int place)
    {
        place += text.Length;
        text = text.TrimStart(Blank);
        place -= text.Length;
        text = text.Trim(Blank);
        if (text.Length == 0) return;
        if (text[0] == '{' && text[^1] == '}')
        {
            Block(text.Substring(1, text.Length - 2), place + 1);
            return;
        }
        if (text[0] == '{')
        {
            Checker.Fail(ScriptErrors.Messages[0] + ": }", place, 1);
            return;
        }
        if (!text.Contains(' ') && text.Length >= 2 && text.EndsWith("()", StringComparison.Ordinal))
        {
            string name = text[..^2];
            if (!CheckOnly) Statements.Add(new ScriptStatement(StatementType.Command, text + ";", Depth) { Target = -1, CallName = name });
            else Calls.Add((name, place));
            ElseAllowed = false;
            return;
        }
        foreach (ScriptWord word in ScriptRegistry.Commands.Where(word => word.Group == 0x592200))
        {
            if (!ScriptScan.StartsWith(text, word.Name)) continue;
            string args = text[word.Name.Length..];
            int argPlace = text.Length + place;
            string spaced = args.TrimStart(Blank);
            argPlace -= spaced.Length;
            args = spaced.TrimEnd(Blank);
            Checker.Reach(argPlace, args.Length);
            ScriptStatement? statement = CheckOnly ? null : new ScriptStatement(StatementType.Command, word.Name.Trim(Blank), Depth) { Command = word };
            bool added = false;
            if (!Command(word, text, place, args, argPlace, statement, ref added)) return;
            if (word.Kind != 2) ElseAllowed = word.Kind == 1;
            return;
        }
        ElseAllowed = false;
        if (Assignment(text, place)) return;
        bool found = false;
        foreach (ScriptWord word in ScriptRegistry.Commands.Where(word => word.Group == 0x592200))
        {
            if (!ScriptScan.StartsWith(text, word.Name.Trim(Blank))) continue;
            Checker.Fail(ScriptErrors.Messages[2] + " " + ParameterWords.Usage(word), 0, 0);
            found = true;
            break;
        }
        if (!found) Checker.Fail(ScriptErrors.Messages[16] + ": " + text, 0, 0);
        Checker.Reach(place, text.Length);
    }

    /// <summary>Reads a statement that sets a variable: a compound assignment, an increment, a decrement or a plain assignment; returns whether the text was one (original 0x557428).</summary>
    public bool Assignment(string text, int place)
    {
        place += text.Length;
        text = text.TrimStart(Blank);
        place -= text.Length;
        text = text.Trim(Blank);
        bool found = false;
        if (Checker.Message.Length > 0 && CheckOnly) return found;
        Checker.Reach(place, text.Length);
        for (int index = 0; index < AssignmentSymbols.Length; index++)
        {
            string symbol = AssignmentSymbols[index];
            int at = text.IndexOf(symbol, StringComparison.Ordinal) + 1;
            if (at <= 0) continue;
            found = true;
            string left = text[..(at - 1)], right = text[(at - 1 + symbol.Length)..];
            if (!CheckOnly) Compile(index, left, right);
            else Verify(index, left, right, text, at, symbol.Length, place);
            break;
        }
        return found;
    }

    private bool Command(ScriptWord word, string text, int place, string args, int argPlace, ScriptStatement? statement, ref bool added)
    {
        switch (word.Kind)
        {
            case 0:
                return Plain(word, args, argPlace, statement, ref added);
            case 1:
                Clause(word, text, place, args, argPlace, statement, ref added, "(S)S", ": if (flag) command;", StatementType.If);
                break;
            case 2:
                Else(text, place, args, argPlace, statement);
                break;
            case 3:
                For(text, place, args, argPlace, statement, ref added);
                break;
            case 4:
                Clause(word, text, place, args, argPlace, statement, ref added, "(S)S", ": while (flag) command;", StatementType.While);
                break;
            case 5:
                Stop(args, statement, ref added);
                break;
            case 6:
                Function(text, place, args, argPlace, statement, ref added);
                break;
            case 7:
                Clause(word, text, place, args, argPlace, statement, ref added, "(S)S", ": with (object) command;", StatementType.Command);
                break;
        }
        return true;
    }

    private bool Plain(ScriptWord word, string args, int argPlace, ScriptStatement? statement, ref bool added)
    {
        if (word.Takes.Length == 0)
        {
            if (args.Length > 0) Checker.Fail(ScriptErrors.Messages[1], Checker.Place, Checker.Length);
            else if (statement is not null)
            {
                statement.Append(";");
                Statements.Add(statement);
                added = true;
            }
            return true;
        }
        string signature = word.Takes, rest = args;
        int place = argPlace, expressions = 0, strings = 0;
        statement?.Append(" ");
        while (signature.Length > 0 && Checker.Message.Length == 0)
        {
            bool bad = false;
            int at = place;
            string parameter = "";
            int comma = ScriptScan.Outside(rest, ',', 1);
            if (signature.Length > 1)
            {
                if (comma == 0) bad = true;
                else
                {
                    parameter = rest[..(comma - 1)].Trim(Blank);
                    Checker.Reach(place, parameter.Length);
                    rest = rest[comma..];
                    place += comma + rest.Length;
                    rest = rest.TrimStart(Blank);
                    place -= rest.Length;
                    rest = rest.TrimEnd(Blank);
                }
            }
            else if (comma > 0 && signature[0] != 'S') bad = true;
            else
            {
                parameter = rest;
                Checker.Reach(place, parameter.Length);
            }
            if (bad)
            {
                Checker.Fail(ScriptErrors.Messages[2] + " " + ParameterWords.Usage(word), place, rest.Length);
                return false;
            }
            Parameter(signature[0], parameter, at, statement, ref expressions, ref strings);
            signature = signature[1..];
            statement?.Append(signature.Length > 0 ? "," : ";");
        }
        if (!CheckOnly && Checker.Message.Length == 0 && statement is not null)
        {
            Statements.Add(statement);
            added = true;
        }
        return true;
    }

    private void Parameter(char letter, string parameter, int place, ScriptStatement? statement, ref int expressions, ref int strings)
    {
        switch (letter)
        {
            case 'R':
                if (!CheckOnly) expressions = statement!.AddExpression(expressions, Expressions.Parse(parameter, false));
                else Checker.Check(parameter, place);
                break;
            case 'M' or 'S':
                if (CheckOnly) break;
                strings = statement!.AddString(strings, Expressions.ParseString(parameter));
                statement.Append(parameter);
                break;
            case 'F' or 'Q':
                if (!SkipFileTest && !parameter.Contains('#') && !parameter.Contains("://") && !FileKnown(parameter) && parameter.Length > 0)
                {
                    Checker.Fail(ScriptErrors.Messages[3] + ": " + parameter, Checker.Place, Checker.Length);
                    break;
                }
                if (CheckOnly) break;
                strings = statement!.AddString(strings, Expressions.ParseString(parameter));
                statement.Append(ScriptScan.FileName(parameter));
                break;
            case 'I':
                Named(ParameterWords.Items, 4, parameter, statement);
                break;
            case 'B':
                Named(ParameterWords.Baddies, 6, parameter, statement);
                break;
            case 'L':
                Named(ParameterWords.Objects, 7, parameter, statement);
                break;
            case 'O':
                Named(ObjectNames.ToArray(), 7, parameter, statement);
                break;
            case 'C':
                int colour = TextCodes.Colour(parameter);
                if (colour < 0) colour = int.TryParse(parameter, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int number) ? number : -1;
                if (colour < 0) Checker.Fail(ScriptErrors.Messages[5] + ": " + parameter, Checker.Place, Checker.Length);
                else if (statement is not null)
                {
                    statement.Value = colour;
                    statement.Append(TextCodes.ColourName(colour));
                }
                break;
            case 'D':
                int direction = ParameterWords.Find(ParameterWords.Directions, parameter);
                if (CheckOnly)
                {
                    if (direction < 0) Checker.Check(parameter, place);
                    break;
                }
                ScriptNode node = direction >= 0 ? new ScriptNode(direction.ToString(CultureInfo.InvariantCulture), null, direction) : Expressions.Parse(parameter, false);
                expressions = statement!.AddExpression(expressions, node);
                break;
        }
    }

    private void Named(string[] words, int message, string parameter, ScriptStatement? statement)
    {
        int index = ParameterWords.Find(words, parameter);
        if (index < 0)
        {
            Checker.Fail(ScriptErrors.Messages[message] + ": " + parameter, Checker.Place, Checker.Length);
            return;
        }
        if (CheckOnly || statement is null) return;
        statement.Value = index;
        statement.Append(parameter);
    }

    private List<(string Text, int Place)>? Parts(string args, string pattern, string usage, string text, int place)
    {
        List<(string Text, int Place)>? parts = ParameterList.Arguments(args, pattern, 1);
        if (parts is null) Checker.Fail(ScriptErrors.Messages[2] + usage, place, text.Length);
        return parts;
    }

    private void Clause(ScriptWord word, string text, int place, string args, int argPlace, ScriptStatement? statement, ref bool added, string pattern, string usage, StatementType type)
    {
        List<(string Text, int Place)>? parts = Parts(args, pattern, usage, text, place);
        if (parts is null) return;
        int bodyPlace = parts[1].Place + argPlace - 1;
        if (CheckOnly)
        {
            Checker.Check(parts[0].Text, parts[0].Place + argPlace - 1);
            if (Checker.Message.Length == 0) Block(parts[1].Text + ";", bodyPlace);
            return;
        }
        ScriptNode condition = Expressions.Parse(parts[0].Text, word.Kind != 7);
        statement!.Expressions[0] = condition;
        int first = Statements.Count;
        switch (word.Kind)
        {
            case 1:
                statement.Type = type;
                statement.Show(statement.Text + " (" + condition.Text + ")");
                break;
            case 4:
                statement.Type = type;
                statement.Show("while (" + condition.Text + ") {");
                statement.Expressions[1] = new ScriptNode("0", null, 0);
                statement.Continue = first;
                break;
            default:
                statement.Show("with (" + condition.Text + ") {");
                break;
        }
        Statements.Add(statement);
        added = true;
        Depth++;
        Block(parts[1].Text + ";", bodyPlace);
        Depth--;
        switch (word.Kind)
        {
            case 1:
                statement.Show(statement.Text + " {");
                Statements.Add(new ScriptStatement(StatementType.IfEnd, "}", Depth));
                break;
            case 4:
                Statements.Add(new ScriptStatement(StatementType.Jump, "}", Depth) { Target = first });
                break;
            default:
                Statements.Add(new ScriptStatement(StatementType.Command, "}", Depth));
                break;
        }
        statement.Target = Statements.Count;
    }

    private void For(string text, int place, string args, int argPlace, ScriptStatement? statement, ref bool added)
    {
        List<(string Text, int Place)>? parts = Parts(args, "(S;S;S)S", ": for (command;flag;command) command;", text, place);
        if (parts is null) return;
        int Where(int index) => parts[index].Place + argPlace - 1;
        if (CheckOnly)
        {
            Block(parts[0].Text + ";", Where(0));
            if (Checker.Message.Length == 0) Checker.Check(parts[1].Text, Where(1));
            if (Checker.Message.Length == 0) Block(parts[2].Text + ";", Where(2));
            if (Checker.Message.Length == 0) Block(parts[3].Text + ";", Where(3));
            return;
        }
        ScriptNode condition = Expressions.Parse(parts[1].Text, true);
        statement!.Expressions[0] = condition;
        statement.Show("while (" + condition.Text + ") {");
        Block(parts[0].Text + ";", Where(0));
        statement.Expressions[1] = new ScriptNode("0", null, 0);
        int first = Statements.Count;
        statement.Type = StatementType.For;
        Statements.Add(statement);
        added = true;
        Depth++;
        Block(parts[3].Text + ";", Where(3));
        statement.Continue = Statements.Count;
        Block(parts[2].Text + ";", Where(2));
        Depth--;
        Statements.Add(new ScriptStatement(StatementType.Jump, "}", Depth) { Target = first });
        statement.Target = Statements.Count;
    }

    private void Else(string text, int place, string args, int argPlace, ScriptStatement? statement)
    {
        if (!ElseAllowed || !CheckOnly && (Statements.Count == 0 || Statements[^1].Type != StatementType.IfEnd))
        {
            Checker.Fail(ScriptErrors.Messages[8], place, text.Length);
            return;
        }
        if (args.Length == 0)
        {
            Checker.Fail(ScriptErrors.Messages[17], Checker.Place, Checker.Length);
            return;
        }
        if (CheckOnly)
        {
            Block(args + ";", argPlace);
            if (args.Trim(Blank).StartsWith('{')) ElseAllowed = false;
            return;
        }
        ScriptStatement end = Statements[^1];
        int first = Statements.Count;
        Depth++;
        Block(args + ";", argPlace);
        Depth--;
        if (Statements.Count >= first + 2 && Statements[first].Type == StatementType.If && Statements[first].Target == Statements.Count)
        {
            ScriptStatement chained = Statements[first];
            chained.Show("else " + chained.Text);
            for (int index = first; index < Statements.Count; index++) Statements[index].Depth--;
        }
        else
        {
            end.Show("} else {");
            Statements.Add(new ScriptStatement(StatementType.Command, "}", Depth));
        }
        end.Type = StatementType.Jump;
        end.Target = Statements.Count - 1;
    }

    private void Stop(string args, ScriptStatement? statement, ref bool added)
    {
        if (args.Length > 0)
        {
            Checker.Fail(ScriptErrors.Messages[1], Checker.Place, Checker.Length);
            return;
        }
        if (CheckOnly) return;
        statement!.Append(";");
        statement.Target = -1;
        Statements.Add(statement);
        added = true;
        int depth = statement.Depth;
        for (int index = Statements.Count - 2; index >= 0; index--)
        {
            ScriptStatement before = Statements[index];
            if (before.Depth >= depth) continue;
            depth = before.Depth;
            if (before.Type is StatementType.For or StatementType.While)
            {
                statement.Target = index;
                return;
            }
        }
    }

    private void Function(string text, int place, string args, int argPlace, ScriptStatement? statement, ref bool added)
    {
        List<(string Text, int Place)>? parts = Parts(args, "S()S", ": function funcname() { commands }", text, place);
        if (parts is null) return;
        string name = parts[0].Text.Trim(Blank);
        if (name.Contains(' '))
        {
            Checker.Fail(ScriptErrors.Messages[18], argPlace, parts[0].Text.Length);
            return;
        }
        int body = parts[1].Place + argPlace - 1;
        if (CheckOnly)
        {
            if (Checker.Message.Length > 0) return;
            Functions.Add((name, place));
            Block(parts[1].Text + ";", body);
            return;
        }
        statement!.FunctionName = name;
        statement.Show("function " + name + "() {");
        statement.Type = StatementType.Jump;
        statement.Depth = 0;
        Statements.Add(statement);
        added = true;
        Functions.Add((name, Statements.Count));
        int saved = Depth;
        Depth = 1;
        Block(parts[1].Text + ";", body);
        Depth = saved;
        Statements.Add(new ScriptStatement(StatementType.FunctionEnd, "}", 0));
        statement.Target = Statements.Count;
    }

    private void Compile(int index, string left, string right)
    {
        ScriptNode? target = Expressions.Parse(left, false);
        ScriptNode? value = index switch
        {
            0 => Expressions.Parse(left + "+(" + right + ")", false),
            1 => Expressions.Parse(left + "-(" + right + ")", false),
            2 => Expressions.Parse(left + "*(" + right + ")", false),
            3 => Expressions.Parse(left + "/(" + right + ")", false),
            4 => Expressions.Parse(left + "+1", false),
            5 => Expressions.Parse(left + "-1", false),
            _ => Expressions.Parse(right, false),
        };
        if (target is null || value is null) return;
        ScriptStatement statement = new(StatementType.Assign, target.Text + " = " + value.Text + ";", Depth);
        statement.Expressions[0] = target;
        statement.Expressions[1] = value;
        Statements.Add(statement);
    }

    private void Verify(int index, string left, string right, string text, int at, int width, int place)
    {
        if (left.Trim(Blank).Contains(' '))
        {
            Checker.Fail(ScriptErrors.Messages[15], place, left.Trim(Blank).Length);
            return;
        }
        if (index < 4)
        {
            Checker.Check(left, place);
            Checker.Check(right, place - 1 + at + width);
        }
        else if (index < 6)
        {
            if (right.Length > 0) Checker.Fail(ScriptErrors.Messages[1], place - 1 + at + width, text.Length + 1 - (at + width));
            else Checker.Check(left, place);
        }
    }
}

/// <summary>The named string lists scripts edit.</summary>
public interface IStringLists
{
    void Add(string list, string text);
    void Remove(string list, string text);
    void Insert(string list, int index, string text);
    void Replace(string list, int index, string text);
    void Delete(string list, int index);
}

/// <summary>Script commands over string lists and links.</summary>
public static class ScriptStrings
{
    /// <summary>addstring (original 0x4F10A0).</summary>
    public static void AddString(IStringLists lists, string list, string text) => lists.Add(list, text);

    /// <summary>removestring (original 0x4F117C).</summary>
    public static void RemoveString(IStringLists lists, string list, string text) => lists.Remove(list, text);

    /// <summary>insertstring (original 0x4F1104).</summary>
    public static void InsertString(IStringLists lists, string list, double index, string text) => lists.Insert(list, ScriptMath.Round(index), text);

    /// <summary>replacestring (original 0x4F1240).</summary>
    public static void ReplaceString(IStringLists lists, string list, double index, string text) => lists.Replace(list, ScriptMath.Round(index), text);

    /// <summary>deletestring (original 0x4F11E0).</summary>
    public static void DeleteString(IStringLists lists, string list, double index) => lists.Delete(list, ScriptMath.Round(index));

    /// <summary>openurl (original 0x4EEF08).</summary>
    public static void OpenUrl(System.Action<string> open, string address) => open(address);
}

/// <summary>The string rules script commands share.</summary>
internal static class ScriptText
{
    /// <summary>Removes leading and trailing characters up to the space.</summary>
    public static string Trim(string text)
    {
        int start = 0, end = text.Length;
        while (start < end && text[start] <= ' ') start++;
        while (end > start && text[end - 1] <= ' ') end--;
        return text[start..end];
    }

    /// <summary>Lower case for the plain letters only.</summary>
    public static string Lower(string text) => string.Create(text.Length, text, static (span, source) =>
    {
        for (int index = 0; index < span.Length; index++) span[index] = source[index] is >= 'A' and <= 'Z' ? (char)(source[index] + 32) : source[index];
    });
}

/// <summary>What went wrong in a script: the message, where it is in the script and how far it reaches.</summary>
public readonly record struct ScriptError(string Message, int Place, int Length);

/// <summary>The messages the original gives for mistakes in scripts, by number.</summary>
public static class ScriptErrors
{
    public static readonly string[] Messages =
    {
        "Missing bracket end", "This command doesn't need arguments!", "Expected format", "File does not exist", "Unknown item", "Unknown color", "Unknown baddy", "Unknown object",
        "No if-clause specified", "Wrong value", "Flags cannot contain spaces!", "Unknown player property", "Unknown attribute", "Flags and variables cannot contain spaces!",
        "Empty flagstring", "Variables cannot contain spaces!", "Unknown command", "Please specify a command to execute!", "Function names cannot contain spaces!", "Unknown function",
    };
}

/// <summary>Cutting a name with brackets into its pieces: the text before a bracket, the bracket, each item between with the commas, the closing bracket, and what follows.</summary>
public static class ScriptTokens
{
    /// <summary>The pieces with the place of each, counted from the script's start by the place the text begins at; a space outside brackets or a bracket never closed gives an error as well (original 0x550C88).</summary>
    public static (List<(string Text, int Place)> Items, ScriptError? Error) Split(string text, int origin)
    {
        List<(string, int)> items = new();
        int place = text.Length + 1;
        text = TrimStart(text);
        place -= text.Length;
        text = Trim(text);
        if (ScriptScan.Outside(text, ' ', 1) > 0) return (items, new ScriptError(ScriptErrors.Messages[13], origin + place - 1, text.Length));
        while (text.Length > 0)
        {
            int round = text.IndexOf('(') + 1, square = text.IndexOf('[') + 1;
            if (round == 0 || square > 0 && round > square) round = square;
            if (round <= 0)
            {
                items.Add((text, place));
                break;
            }
            if (round > 1) items.Add((text[..(round - 1)], place));
            int close = ScriptScan.Closer(text[(round - 1)..]);
            if (close == 0) return (items, new ScriptError(ScriptErrors.Messages[0] + ": " + (text[round - 1] == '(' ? ")" : "]"), origin + place + round - 2, 1));
            items.Add((text[round - 1].ToString(), place + round - 1));
            string between = text.Substring(round, close - 2);
            int at = place + round;
            while (true)
            {
                int comma = ScriptScan.Outside(between, ',', 1);
                if (comma == 0) comma = between.Length + 1;
                items.Add((between[..(comma - 1)], at));
                if (comma > between.Length) break;
                items.Add((",", at + comma - 1));
                between = between[comma..];
                at += comma;
            }
            items.Add((text[round + close - 2].ToString(), place + round + close - 2));
            text = text[(round + close - 1)..];
            place += round + close - 1;
        }
        return (items, null);
    }

    private static string TrimStart(string value)
    {
        int start = 0;
        while (start < value.Length && value[start] <= ' ') start++;
        return value[start..];
    }

    private static string Trim(string value)
    {
        string head = TrimStart(value);
        int end = head.Length;
        while (end > 0 && head[end - 1] <= ' ') end--;
        return head[..end];
    }
}

/// <summary>The script's token list as the wrapping commands use it.</summary>
public interface ITokens
{
    void Clear();
    void Wrap(string text, string delimiters, int width, int mode, int limit);
}

/// <summary>Script commands that wrap text, read signs aloud and replace an NPC's picture.</summary>
public static class ScriptWrapping
{
    private const string Delimiters = " ,", Marker = "@";
    private const int Unlimited = 0, Limited = 1, SingleRow = 1, SpeechlessAction = 2;

    /// <summary>wraptext (original 0x4EF2C4).</summary>
    public static void WrapText(ITokens tokens, double width, string delimiters, string text)
    {
        tokens.Clear();
        tokens.Wrap(text, Delimiters + ScriptScenes.Trim(delimiters), ScriptMath.Round(width), Unlimited, SingleRow);
    }

    /// <summary>wraptext2, which drops a leading marker and limits the height in text lines (original 0x4EF37C).</summary>
    public static void WrapTextLimited(ITokens tokens, double width, double lines, int lineHeight, string delimiters, string text)
    {
        string body = ScriptScenes.Trim(text);
        if (body.StartsWith(Marker, StringComparison.Ordinal)) body = body[1..];
        tokens.Clear();
        tokens.Wrap(body, Delimiters + ScriptScenes.Trim(delimiters), ScriptMath.Round(width), Limited, ScriptMath.Round(lines * lineHeight));
    }

    /// <summary>say shows the text of one of the level's signs (original 0x4EB38C).</summary>
    public static void SaySign(bool inLevel, Func<int> action, double index, int signs, Func<int, string> text, Action<string, bool> speak)
    {
        if (!inLevel || action() == SpeechlessAction) return;
        int at = ScriptMath.Round(index);
        if (at < 0 || at >= signs) return;
        string words = text(at);
        if (words.Length > 0) speak(words, false);
    }

    /// <summary>setgif gives the NPC a picture and ends its character and partial display (original 0x4EDD00).</summary>
    public static void SetPicture(Action show, Action<string> load, ScriptNpc npc, string picture)
    {
        show();
        load(picture);
        npc.IsCharacter = false;
        npc.Part = default;
    }
}

/// <summary>Colour names and the ways text is disguised or escaped.</summary>
public static class TextCodes
{
    private const string Plain = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz_";
    private static readonly string[] Colours = { "white", "yellow", "orange", "pink", "red", "darkred", "lightgreen", "green", "darkgreen", "lightblue", "blue", "darkblue", "brown", "cynober", "purple", "darkpurple", "lightgray", "gray", "black", "transparent" };

    /// <summary>Letters, digits and underscores stay; anything else becomes a percent sign and three digits (original 0x55184C).</summary>
    public static string Escape(string text)
    {
        StringBuilder made = new();
        foreach (char value in text)
            if (Plain.IndexOf(value) >= 0) made.Append(value);
            else made.Append('%').Append(((int)(byte)value).ToString("D3"));
        return made.ToString();
    }

    /// <summary>The number of a colour name in any case, or -1 (original 0x5519B4).</summary>
    public static int Colour(string name) => Array.IndexOf(Colours, name.ToLowerInvariant());

    private static readonly string[] Later = { "orange", "darkred", "black", "darkred", "black", "gray", "lightblue" };

    /// <summary>The name written for a colour number in a statement, empty past the table (original table 0x592A64).</summary>
    public static string ColourName(int number) => number < Colours.Length ? Colours[number] : number - Colours.Length < Later.Length ? Later[number - Colours.Length] : "";

    /// <summary>Original 0x551A40.</summary>
    public static string Disguise(string text) => Each(text, value => ~(value + 10));

    /// <summary>Original 0x551AD8.</summary>
    public static string Reveal(string text) => Each(text, value => ~value - 10);

    private static string Each(string text, Func<int, int> change) => string.Create(text.Length, (text, change), (made, state) =>
    {
        for (int at = 0; at < made.Length; at++) made[at] = (char)(byte)state.change(state.text[at]);
    });
}

/// <summary>The look a script gives shown text: "font@style@text", the style holding b, i, u, s and one of c or r.</summary>
public readonly record struct TextStyle(string Font, bool Bold, bool Italic, bool Underline, bool Strike, int Align)
{
    /// <summary>The font used when none is named.</summary>
    public const string DefaultFont = "Tempus Sans ITC";

    /// <summary>The style bits as the original keeps them: 1 bold, 2 italic, 4 underline, 8 strike.</summary>
    public int Bits => (Bold ? 1 : 0) | (Italic ? 2 : 0) | (Underline ? 4 : 0) | (Strike ? 8 : 0);

    /// <summary>Splits off a leading font and style from the text; alignment is 0 for c, 1 for r, else -1 (original 0x551148).</summary>
    public static (TextStyle Style, string Text) Split(string text)
    {
        string font = "", style = "";
        int at = text.IndexOf('@');
        if (at >= 0)
        {
            font = Trim(text[..at]);
            text = text[(at + 1)..];
            at = text.IndexOf('@');
            if (at >= 0)
            {
                style = Trim(text[..at]);
                text = text[(at + 1)..];
            }
        }
        if (font.Length == 0) font = DefaultFont;
        return (new TextStyle(font, style.Contains('b'), style.Contains('i'), style.Contains('u'), style.Contains('s'), style.Contains('c') ? 0 : style.Contains('r') ? 1 : -1), text);
    }

    private static string Trim(string value)
    {
        int start = 0, end = value.Length;
        while (start < end && value[start] <= ' ') start++;
        while (end > start && value[end - 1] <= ' ') end--;
        return value[start..end];
    }
}
