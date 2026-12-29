using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace nvidiaProfileInspector.Common.Meta
{
    /// <summary>Group names carry a number that only controls their order, like "2.1 - Present Method".</summary>
    public static class SettingGroupName
    {
        private static readonly Regex _prefix = new Regex(@"^(\d+(?:\.\d+)*)\s*-\s*", RegexOptions.CultureInvariant);

        // The list sorts by group, so every name is parsed only once.
        private static readonly ConcurrentDictionary<string, int[]> _numbers = new ConcurrentDictionary<string, int[]>();

        public static IComparer<string> Comparer { get; } = Comparer<string>.Create(Compare);

        public static string GetTitle(string groupName)
        {
            return _prefix.Replace(groupName ?? "", "");
        }

        // By number first, so that "10" follows "9". Names without a number go last.
        private static int Compare(string x, string y)
        {
            if (string.Equals(x, y, StringComparison.Ordinal))
                return 0;

            var numbersX = _numbers.GetOrAdd(x ?? "", GetNumbers);
            var numbersY = _numbers.GetOrAdd(y ?? "", GetNumbers);
            if (numbersX.Length == 0 || numbersY.Length == 0)
            {
                var missing = (numbersX.Length == 0).CompareTo(numbersY.Length == 0);
                return missing != 0 ? missing : string.Compare(x, y, StringComparison.CurrentCulture);
            }

            for (int i = 0; i < Math.Max(numbersX.Length, numbersY.Length); i++)
            {
                var result = (i < numbersX.Length ? numbersX[i] : 0).CompareTo(i < numbersY.Length ? numbersY[i] : 0);
                if (result != 0)
                    return result;
            }

            return string.Compare(x, y, StringComparison.CurrentCulture);
        }

        private static int[] GetNumbers(string groupName)
        {
            var match = _prefix.Match(groupName);
            return match.Success
                ? match.Groups[1].Value.Split('.').Select(x => int.TryParse(x, out var number) ? number : int.MaxValue).ToArray()
                : Array.Empty<int>();
        }
    }
}
