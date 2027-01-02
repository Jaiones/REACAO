using System.Text.RegularExpressions;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

// A lista numerada do aviso (SafetyFixes) e a do CHANGELOG são a mesma, e toda correção contra a segurança citada no
// CHANGELOG está no aviso (coordenador, 26/12). As novas têm arquivo próprio e não entram na numeração (ADR 0291).
public sealed class SafetyFixesChangelogTests
{
    private static readonly string Changelog = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "CHANGELOG.md"));

    private static List<int> Section()
    {
        var start = Changelog.IndexOf("### Correções contra a segurança", StringComparison.Ordinal);
        Assert.True(start >= 0, "falta a seção \"Correções contra a segurança\" no CHANGELOG");
        var end = Changelog.IndexOf("\n### ", start + 4, StringComparison.Ordinal);
        return Regex.Matches(Changelog[start..end], @"^\d+\. #(\d+):", RegexOptions.Multiline).Select(m => int.Parse(m.Groups[1].Value)).ToList();
    }

    [Fact]
    public void Changelog_section_lists_the_same_fixes_in_the_same_order()
    {
        Assert.Equal(SafetyFixes.All.Where(f => f.Level > 0).Select(f => f.Pr), Section());
    }

    [Fact]
    public void Every_pr_cited_with_contra_a_seguranca_is_in_the_list()
    {
        var listed = SafetyFixes.All.Select(f => f.Pr).ToHashSet();
        var cited = Changelog.Split('\n').Where(l => l.Contains("contra a segurança", StringComparison.Ordinal))
            .SelectMany(l => Regex.Matches(l, @"#(\d{3,})").Select(m => int.Parse(m.Groups[1].Value))).Distinct().ToList();
        Assert.All(cited, pr => Assert.Contains(pr, listed));
    }
}
