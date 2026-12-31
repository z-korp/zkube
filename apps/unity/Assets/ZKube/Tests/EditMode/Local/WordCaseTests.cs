using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

namespace ZKube.Local.Tests
{
    public sealed class WordCaseTests
    {
        private static readonly Regex ChangesCase = new Regex(
            @"\.ToUpper\w*\(|\.ToLower\w*\(|ToTitleCase|FontStyles\.(UpperCase|LowerCase|SmallCaps)|<(uppercase|lowercase|allcaps|smallcaps)>");
        private static readonly string[] NotWords = { "Integration/Execution/ExecutionReconciler.Economy.cs" };

        [Test] public void NoCodeChangesTheCaseOfAPlayersWord()
        {
            string root = Path.Combine(Application.dataPath, "ZKube");
            var files = new[] { "Runtime", "Local", "Integration" }.SelectMany(folder => Directory.GetFiles(Path.Combine(root, folder), "*.cs", SearchOption.AllDirectories))
                .Select(path => path.Replace('\\', '/')).Where(path => !NotWords.Any(skipped => path.EndsWith(skipped))).ToArray();
            Assert.That(files.Length, Is.GreaterThan(50), "the player's code is scanned");
            var found = files.SelectMany(path => File.ReadAllLines(path).Select((line, at) => (path, line, at))
                .Where(entry => ChangesCase.IsMatch(entry.line))
                .Select(entry => entry.path.Substring(root.Length + 1) + ":" + (entry.at + 1) + ": " + entry.line.Trim())).ToArray();
            Assert.IsEmpty(found, "Write the case in assets/words instead:\n" + string.Join("\n", found));
        }
    }
}
