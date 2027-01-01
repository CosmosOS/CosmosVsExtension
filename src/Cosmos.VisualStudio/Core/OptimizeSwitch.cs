using System.Text.RegularExpressions;

namespace Cosmos.VisualStudio.Core
{
    /// <summary>
    /// Whether Debug builds of the kernel are optimized: the <c>CosmosOptimize</c> property of
    /// the project file, on unless the file turns it off.
    /// Off is written with a Debug condition on the element, so a Release build stays optimized.
    /// It is read back under any condition, on the element or on its group: the Cosmos docs put
    /// it in a PropertyGroup of the Debug configuration.
    /// </summary>
    public static class OptimizeSwitch
    {
        public const string Property = "CosmosOptimize";
        public const string DebugCondition = "'$(Configuration)' == 'Debug'";

        private const string DebugOff = "<" + Property + " Condition=\"" + DebugCondition + "\">false</" + Property + ">";

        public static bool Read(string content) => !Regex.IsMatch(content, Element("false"), RegexOptions.IgnoreCase);

        public static string Write(string content, bool optimize)
        {
            // Every save of the window comes through here: a file that already says so keeps its form.
            if (Read(content) == optimize)
            {
                return content;
            }
            if (optimize)
            {
                return Remove(content, "false");
            }

            // An explicit "true" further down would win over the element added here.
            content = Remove(content, "[^<]*");
            Match group = Regex.Match(content, "<PropertyGroup[^>]*>");
            if (!group.Success)
            {
                return content;
            }
            string newline = content.Contains("\r\n") ? "\r\n" : "\n";
            return content.Insert(group.Index + group.Length, newline + "    " + DebugOff);
        }

        /// <summary>The property with any attributes, holding the given value.</summary>
        private static string Element(string value) => "<" + Property + "(?:\\s[^>]*)?>\\s*" + value + "\\s*</" + Property + ">";

        /// <summary>Removes the elements, along with the line each one sat on.</summary>
        private static string Remove(string content, string value)
        {
            content = Regex.Replace(content, "\\r?\\n[ \\t]*" + Element(value) + "[ \\t]*(?=\\r?\\n)", "", RegexOptions.IgnoreCase);
            return Regex.Replace(content, Element(value), "", RegexOptions.IgnoreCase);
        }
    }
}
