using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace Pacific2027.Staff;

/// <summary>Makes the war will and points in the letters' choices count for more, in what they do and in what they say. No game types: tested offline.</summary>
internal static class LetterScale
{
    private static string Times(string number, double by) => Math.Round(double.Parse(number, CultureInfo.InvariantCulture) * by).ToString(CultureInfo.InvariantCulture);

    internal static string Text(string text, double will, double points)
    {
        // A trait that gives +1 for each battle is the base mod's own figure and stays.
        if (string.IsNullOrEmpty(text) || text.Contains("every battle")) return text;
        text = Regex.Replace(text, @"\b([Ww]ar will )([−+-])(\d+)", m => m.Groups[1].Value + m.Groups[2].Value + Times(m.Groups[3].Value, will));
        return Regex.Replace(text, @"\b(Points )([−+-])(\d+)", m => m.Groups[1].Value + m.Groups[2].Value + Times(m.Groups[3].Value, points));
    }

    internal static JObject Scale(JObject book, double will, double points)
    {
        foreach (var choice in (book["events"] as JArray ?? new JArray()).SelectMany(e => e["choices"] as JArray ?? new JArray()).OfType<JObject>())
        {
            foreach (var o in choice.DescendantsAndSelf().OfType<JObject>().ToList())
            {
                string op = (string)o["op"];
                double by = op == "warWill" ? will : op == "points" ? points : 1;
                if (by != 1 && o["amount"] != null && double.TryParse((string)o["amount"], NumberStyles.Float, CultureInfo.InvariantCulture, out double n)) o["amount"] = Times(n.ToString(CultureInfo.InvariantCulture), by);
            }
            foreach (var line in (choice["lines"] as JArray ?? new JArray()).OfType<JObject>())
                if (line["text"] != null) line["text"] = Text((string)line["text"], will, points);
        }
        return book;
    }
}
