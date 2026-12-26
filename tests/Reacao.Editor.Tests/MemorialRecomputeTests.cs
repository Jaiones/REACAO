using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Reacao.Catalogs;
using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// O memorial como quem confere à mão: em 20 barras sorteadas do galpão gerado, cada passo da apostila cuja fórmula é
/// uma conta (só símbolos da tabela do passo, números e + − · / ² √ parênteses) é refeito só com o que está impresso: a
/// fórmula e os valores da tabela, com os 5 algarismos que o memorial mostra. O resultado tem de dar o valor impresso
/// no título do passo, e o aproveitamento impresso tem de ser o esforço impresso sobre a resistência impressa.
/// </summary>
public sealed partial class MemorialRecomputeTests
{
    private sealed record Step(string Title, double? Value, double? Utilization, string Formula, IReadOnlyList<(string Name, double Value)> Symbols);

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private static double? Number(string text)
    {
        var t = text.Trim().Replace(".", "", StringComparison.Ordinal).Replace(',', '.').Replace('−', '-');
        var m = NumberRegex().Match(t);
        return m.Success && double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    /// <summary>Os passos da apostila, lidos do HTML na ordem em que aparecem.</summary>
    private static List<(string Element, Step Step)> Parse(string html)
    {
        var steps = new List<(string, Step)>();
        var element = "";
        foreach (Match block in BlockRegex().Matches(html))
        {
            if (block.Groups["h3"].Success)
            {
                element = WebUtility.HtmlDecode(block.Groups["h3"].Value);
                continue;
            }

            var summary = WebUtility.HtmlDecode(Regex.Replace(block.Groups["summary"].Value, "<[^>]+>", ""));
            var formula = WebUtility.HtmlDecode(block.Groups["formula"].Value);
            var rows = RowRegex().Matches(block.Groups["table"].Value)
                .Select(r => (Name: WebUtility.HtmlDecode(r.Groups[1].Value), Value: Number(WebUtility.HtmlDecode(r.Groups[2].Value))))
                .Where(r => r.Value is not null).Select(r => (r.Name, r.Value!.Value)).ToList();
            var eq = summary.IndexOf(" = ", StringComparison.Ordinal);
            var dash = summary.IndexOf(" — ", StringComparison.Ordinal);
            var title = eq >= 0 ? summary[..eq] : dash >= 0 ? summary[..dash] : summary;
            double? value = eq >= 0 ? Number(summary[(eq + 3)..(dash > eq ? dash : summary.Length)]) : null;
            var util = UtilRegex().Match(summary) is { Success: true } u ? Number(u.Groups[1].Value) : null;
            steps.Add((element, new Step(title, value, util, formula, rows)));
        }

        return steps;
    }

    /// <summary>
    /// Contas que a fórmula do passo permite refazer: cada parte "X = expressão" (separadas por ", "), com o alvo no valor
    /// do passo (a primeira) ou no símbolo X da tabela; a verificação "expressão ≤ 1,0", com os valores em módulo (com
    /// " e " entre duas verificações, vale a maior); e, na forma "X = expressão ≤ Y" da madeira, também X/Y contra o
    /// aproveitamento impresso.
    /// </summary>
    internal static IEnumerable<(string What, double Again, double Printed)> Checks(string formula, double? value, IReadOnlyList<(string Name, double Value)> symbols, double? utilization = null)
    {
        var parts = formula.Split([", ", "; "], StringSplitOptions.None);
        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            if (part.Contains('→'))
                continue;
            // Duas interações ligadas por " e ": o valor do passo é a maior.
            if (value is { } both && part.Split(" e ") is { Length: 2 } pair
                && pair.Select(x => x.Split('≤')).ToList() is var sides && sides.All(x => x.Length == 2 && !x[0].Contains('=') && Regex.IsMatch(x[1].Trim(), @"^[0-9]+(,[0-9]+)?$"))
                && sides.Select(x => Evaluate(x[0], symbols, abs: true)).ToList() is var lhs2 && lhs2.All(x => x is not null))
            {
                yield return (part, Math.Max(lhs2[0]!.Value, lhs2[1]!.Value), both);
                continue;
            }

            // "X = expressão ≤ Y", com Y símbolo: a conta de X e o aproveitamento X/Y.
            if (part.Split('≤') is { Length: 2 } limit && limit[0].Contains('=') && !Regex.IsMatch(limit[1].Trim(), @"^[0-9]+(,[0-9]+)?$"))
            {
                var x = limit[0].Split('=')[0].Trim();
                foreach (var c in Checks(limit[0], symbols.Any(s => s.Name == x) ? null : value, symbols))
                    yield return c;
                if (utilization is { } u && symbols.Where(s => s.Name == x).ToList() is { Count: 1 } mine && Evaluate(limit[1], symbols, abs: true) is { } cap && cap != 0)
                    yield return ($"{x}/{limit[1].Trim()}", Math.Abs(mine[0].Value) / cap, u);
                continue;
            }
            // Só "expressão ≤ número" (a verificação da interação): o valor do passo é a expressão.
            if (part.Split('≤') is { Length: 2 } rel && value is { } v && !rel[0].Contains('=') && Number(rel[1]) is not null && Regex.IsMatch(rel[1].Trim(), @"^[0-9]+(,[0-9]+)?$")
                && Evaluate(rel[0], symbols, abs: true) is { } lhs)
            {
                yield return (part, lhs, v);
                continue;
            }

            if (part.Split('=') is not { Length: 2 } eq || eq[0].IndexOfAny(['≤', '≥', '<', '>', ';']) >= 0)
                continue;
            var name = eq[0].Trim();
            double? target = i == 0 ? value : null;
            if (symbols.Where(x => x.Name == name).ToList() is { Count: 1 } own)
                target = own[0].Value;
            if (target is { } t && Evaluate(eq[1], symbols.Where(x => x.Name != name).ToList()) is { } again)
                yield return (part, again, t);
        }
    }

    /// <summary>Expressão com os símbolos trocados pelos valores; nula se sobrar texto que não é conta.</summary>
    internal static double? Evaluate(string expression, IReadOnlyList<(string Name, double Value)> symbols, bool abs = false)
    {
        if (expression.IndexOfAny(['≤', '≥', '<', '>', ';', '=']) >= 0)
            return null;
        var text = expression;
        // Símbolos mais longos primeiro (N_c,Rd antes de N); cada um vira o valor entre parênteses.
        var table = symbols.GroupBy(s => s.Name).Where(g => g.Count() == 1).Select(g => g.Single()).OrderByDescending(s => s.Name.Length).ToList();
        var marks = new List<double>();
        foreach (var (name, value) in table)
        {
            if (name.Length == 0 || !text.Contains(name, StringComparison.Ordinal))
                continue;
            text = text.Replace(name, $"#{marks.Count}#", StringComparison.Ordinal);
            marks.Add(abs ? Math.Abs(value) : value);
        }

        if (marks.Count == 0)
            return null;
        text = Regex.Replace(text, @"#(\d+)#", m => "(" + marks[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)].ToString("R", CultureInfo.InvariantCulture) + ")");
        text = text.Replace('·', '*').Replace('×', '*').Replace('−', '-').Replace("²", "^2").Replace("³", "^3").Replace(" ", "");
        text = Regex.Replace(text, @"(\d),(\d)", "$1.$2");
        if (!ExpressionRegex().IsMatch(text))
            return null;
        try
        {
            var p = new Parser(text);
            var v = p.Expr();
            return p.Done ? v : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private sealed class Parser(string s)
    {
        private int _i;

        public bool Done => _i == s.Length;

        public double Expr()
        {
            var v = Term();
            while (_i < s.Length && s[_i] is '+' or '-')
                v = s[_i++] == '+' ? v + Term() : v - Term();
            return v;
        }

        private double Term()
        {
            var v = Power();
            while (_i < s.Length && (s[_i] is '*' or '/' || s[_i] is '(' or '√' || char.IsDigit(s[_i])))
            {
                if (s[_i] == '*') { _i++; v *= Power(); }
                else if (s[_i] == '/') { _i++; v /= Power(); }
                else v *= Power(); // multiplicação implícita: 2(…)
            }

            return v;
        }

        private double Power()
        {
            var v = Unary();
            if (_i < s.Length && s[_i] == '^')
            {
                _i++;
                v = Math.Pow(v, Unary());
            }

            return v;
        }

        private double Unary()
        {
            if (_i < s.Length && s[_i] == '-') { _i++; return -Unary(); }
            if (_i < s.Length && s[_i] == '√') { _i++; return Math.Sqrt(Unary()); }
            if (_i < s.Length && s[_i] == '(')
            {
                _i++;
                var v = Expr();
                if (_i >= s.Length || s[_i] != ')')
                    throw new FormatException();
                _i++;
                return v;
            }

            var start = _i;
            while (_i < s.Length && (char.IsDigit(s[_i]) || s[_i] is '.' or 'E' or 'e' || (s[_i] is '-' or '+' && _i > start && s[_i - 1] is 'E' or 'e')))
                _i++;
            if (start == _i || !double.TryParse(s[start.._i], NumberStyles.Float, CultureInfo.InvariantCulture, out var n))
                throw new FormatException();
            return n;
        }
    }

    [Fact]
    public void Avaliador_confere_contas_simples()
    {
        Assert.Equal(250000 * 0.01 / 1.1, Evaluate("A_g·f_y/γ_a1", [("A_g", 0.01), ("f_y", 250000), ("γ_a1", 1.1)])!.Value, 9);
        Assert.Equal(Math.Sqrt(2.0 * 3) + 1, Evaluate("√(a·b) + 1", [("a", 2), ("b", 3)])!.Value, 9);
        Assert.Equal(0.5 * 4 * 4, Evaluate("0,5·L²", [("L", 4)])!.Value, 9);
        Assert.Null(Evaluate("λ ≤ λ_p", [("λ", 1), ("λ_p", 2)]));
        Assert.Null(Evaluate("M_pl se λ", [("M_pl", 1)]));
        // Duas partes: V_Rd no valor do passo e V_pl no símbolo; a interação em módulo.
        var c = Checks("V_Rd = V_pl / γ_a1, V_pl = 0,60 · A_w · f_y", 100, [("V_pl", 110), ("γ_a1", 1.1), ("A_w", 0.001), ("f_y", 250000)]).ToList();
        Assert.Equal([(100.0, 100.0), (150.0, 110.0)], c.Select(x => (Math.Round(x.Again, 9), x.Printed)));
        Assert.Equal(0.5 + 0.25, Checks("N_Sd/(2·N_Rd) + M_Sd/M_Rd ≤ 1,0", 0.75, [("N_Sd", -100), ("N_Rd", 100), ("M_Sd", -1), ("M_Rd", 4)]).Single().Again, 9);
    }

    /// <summary>Refaz as contas dos passos dos elementos escolhidos e lista as que não fecham com o impresso.</summary>
    private static (List<string> Bad, int Evaluated, int Utilizations) Recompute(List<(string Element, Step Step)> steps, IReadOnlySet<string> picked)
    {
        var bad = new List<string>();
        var (evaluated, utilizations) = (0, 0);
        foreach (var (element, step) in steps.Where(s => picked.Contains(s.Element)))
        {
            foreach (var (what, again, printed) in Checks(step.Formula, step.Value, step.Symbols, step.Utilization))
            {
                // 5 algarismos em cada número impresso: até ~0,1% somando os arredondamentos de uma conta de vários fatores;
                // o aproveitamento (X/Y da madeira) sai com 3 casas.
                var ratio3 = what.Contains('/') && !what.Contains('=') && !what.Contains('≤');
                if (ratio3)
                    utilizations++;
                else
                    evaluated++;
                if (Math.Abs(again - printed) > (ratio3 ? 2e-3 * Math.Max(printed, 1) + 1e-3 : 2e-3 * Math.Max(Math.Abs(printed), 1e-9) + 1e-9))
                    bad.Add($"{element} | {step.Title}: {what} dá {again:G6} com os valores impressos, mas o memorial mostra {printed:G6}");
            }

            // Aproveitamento: o maior "Sd" da tabela sobre o valor do passo (a resistência), quando o passo dá os dois.
            if (step.Utilization is { } u && step.Value is { } rd && rd != 0 && step.Symbols.Where(x => x.Name.Contains("Sd", StringComparison.Ordinal)).ToList() is { Count: 1 } sd)
            {
                utilizations++;
                var ratio = Math.Abs(sd[0].Value / rd);
                if (Math.Abs(ratio - u) > 2e-3 * Math.Max(u, 1) + 1e-3)
                    bad.Add($"{element} | {step.Title}: {sd[0].Name}/valor = {ratio:0.000}, mas o aproveitamento impresso é {u:0.000}");
            }
        }

        return (bad, evaluated, utilizations);
    }

    [Fact]
    public void Contas_das_barras_sorteadas_saem_do_que_esta_impresso()
    {
        var doc = ShedSweepTests.Shed(25, 6, 5, 8, 0.10, 0.6);
        var set = AnalysisRunner.Run(doc, 0, TestContext.Current.CancellationToken);
        var memorial = ProjectMemorial.Build(ModelBridge.ToModel(doc), set, ApostilaLevel.Tutorial);
        var steps = Parse(memorial.ToHtml());
        var bars = steps.Select(s => s.Element).Where(e => e.StartsWith("Barra", StringComparison.Ordinal) || e.Contains("Barras", StringComparison.Ordinal)).Distinct().ToList();
        Assert.True(bars.Count >= 20, $"só {bars.Count} barras no memorial");
        var r = new Random(20261234);
        var picked = bars.OrderBy(_ => r.Next()).Take(20).ToHashSet();

        var (bad, evaluated, utilizations) = Recompute(steps, picked);
        Assert.True(evaluated >= 80, $"só {evaluated} contas refeitas nas 20 barras");
        Assert.True(utilizations >= 15, $"só {utilizations} aproveitamentos conferidos nas 20 barras");
        Assert.True(bad.Count == 0, $"{bad.Count} contas não fecham (de {evaluated} e {utilizations} aproveitamentos):\n" + string.Join("\n", bad.Take(40)));
    }

    /// <summary>
    /// A mesma conferência em 20 peças de outros tipos: 6 vigas mistas do prédio de aço gerado (Anexo L), 6 perfis
    /// formados a frio (Ue das terças e longarinas do galpão), 7 tubos circulares da passarela treliçada e a laje mista
    /// (Anexo N) do modelo de steel deck.
    /// </summary>
    [Fact]
    public void Contas_de_mistas_formados_a_frio_e_tubos_saem_do_que_esta_impresso()
    {
        var ct = TestContext.Current.CancellationToken;
        var r = new Random(20261226);
        var bad = new List<string>();
        var (evaluated, utilizations) = (0, 0);
        var counts = new List<string>();
        void Sample(string what, ModelDocument doc, Func<Reacao.Codes.Memorial.ApostilaElement, bool> kind, int take)
        {
            var set = AnalysisRunner.Run(doc, 0, ct);
            var memorial = ProjectMemorial.Build(ModelBridge.ToModel(doc), set, ApostilaLevel.Tutorial);
            var names = memorial.Elements.Where(kind).Select(e => e.Name).Distinct().ToList();
            Assert.True(names.Count >= take, $"{what}: só {names.Count} no memorial");
            // O título do elemento no HTML é o nome, ou "grupo: nome" quando o memorial tem mais de um grupo.
            var picked = names.OrderBy(_ => r.Next()).Take(take).SelectMany(n => memorial.Elements.Where(e => e.Name == n).SelectMany(e => new[] { n, $"{e.Group}: {n}" })).ToHashSet();
            var html = memorial.ToHtml();
            var (b, e, u) = Recompute(Parse(html), picked);
            Assert.True(e >= 2 * take, $"{what}: só {e} contas refeitas em {take} peças");
            counts.Add($"{what}: {e} contas, {u} aproveitamentos");
            bad.AddRange(b);
            evaluated += e;
            utilizations += u;
        }

        Sample("vigas mistas", SteelBuildingTests.Building(), e => e.Checks.Any(c => c.Id == "nbr8800.mista"), 6);
        Sample("formados a frio", ShedSweepTests.Shed(25, 6, 5, 8, 0.10, 0.6), e => e.Name.Contains("(Ue ", StringComparison.Ordinal) && e.Checks.Count > 0, 6);
        Sample("tubos", WalkwayTests.Walkway(), e => e.Name.Contains("(Tubo", StringComparison.Ordinal) && e.Checks.Count > 0, 7);
        Sample("laje mista", ModelBridge.FromModel(DeckSlabChecksTests.Deck()), e => e.Group == ProjectMemorial.DeckGroup, 1);

        Assert.True(evaluated >= 150 && utilizations >= 40, $"poucas contas refeitas: {string.Join("; ", counts)}");
        Assert.True(bad.Count == 0, $"{bad.Count} contas não fecham ({string.Join("; ", counts)}):\n" + string.Join("\n", bad.Take(60)));
    }

    /// <summary>
    /// Pórtico de duas águas planas com 3 pilares, 2 vigas e 2 diagonais, com peso nas vigas e vento no topo: cada barra
    /// com a seção que a função dá.
    /// </summary>
    private static StructuralModel Frame(Func<int, Section> section, Material material)
    {
        var m = new StructuralModel();
        var bases = Enumerable.Range(0, 3).Select(i => m.AddNode(1 + i, 6 * i, 0, 0)).ToArray();
        var tops = Enumerable.Range(0, 3).Select(i => m.AddNode(4 + i, 6 * i, 0, 4)).ToArray();
        var id = 0;
        Member Add(Node a, Node b, MemberRole role, bool pinned = false)
        {
            var member = new Member(++id, a, b, section(id), material) { Design = new MemberDesign { Role = role } };
            if (pinned)
                member = member.WithConnections(EndConnection.Pinned, EndConnection.Pinned);
            return m.AddMember(member);
        }

        for (var i = 0; i < 3; i++)
            Add(bases[i], tops[i], MemberRole.Column);
        var beams = new[] { Add(tops[0], tops[1], MemberRole.Beam), Add(tops[1], tops[2], MemberRole.Beam) };
        Add(bases[0], tops[1], MemberRole.Brace, true);
        Add(bases[2], tops[1], MemberRole.Brace, true);
        // Rótula no plano do pórtico; fora dele, o pé engastado segura o pórtico plano.
        foreach (var n in bases)
            m.AddSupport(new Support(n, [true, true, true, true, false, true]));
        var g = m.AddLoadCase(new LoadCase("G") { Nature = LoadNature.Permanent });
        foreach (var beam in beams)
            g.Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -6));
        var w = m.AddLoadCase(new LoadCase("V") { Nature = LoadNature.Wind });
        w.Add(new NodalLoad(tops[0], Fx: 8));
        m.AddCombination("ELU", (g, 1.4), (w, 1.4));
        m.AddCombination("ELU2", (g, 1.0), (w, -1.4));
        return m;
    }

    /// <summary>
    /// A mesma conferência na madeira (NBR 7190-1:2022, pórtico de D30 com 7 seções retangulares) e nos perfis compostos
    /// de aço (NBR 8800:2024: dois U em caixão e em I soldados, duas cantoneiras em T com presilhas, dois I em cruz).
    /// O alumínio ainda não tem verificação no programa.
    /// </summary>
    [Fact]
    public void Contas_de_madeira_e_de_perfis_compostos_saem_do_que_esta_impresso()
    {
        var ct = TestContext.Current.CancellationToken;
        var bad = new List<string>();
        var counts = new List<string>();
        var (evaluated, utilizations) = (0, 0);
        void Check(string what, StructuralModel model, int least)
        {
            var set = AnalysisRunner.Run(ModelBridge.FromModel(model), 0, ct);
            var memorial = ProjectMemorial.Build(model, set, ApostilaLevel.Tutorial);
            var elements = memorial.Elements.Where(e => e.Checks.Count > 0).ToList();
            Assert.True(elements.Count >= least, $"{what}: só {elements.Count} barras verificadas no memorial: " + string.Join(" | ", memorial.Elements.Select(e => e.Name + " " + string.Join(",", e.Notes.Select(n => n.Id)))));
            var picked = elements.SelectMany(e => new[] { e.Name, $"{e.Group}: {e.Name}" }).ToHashSet();
            var (b, e, u) = Recompute(Parse(memorial.ToHtml()), picked);
            Assert.True(e >= 2 * least, $"{what}: só {e} contas refeitas");
            counts.Add($"{what}: {e} contas, {u} aproveitamentos");
            bad.AddRange(b.Select(x => $"{what}: {x}"));
            evaluated += e;
            utilizations += u;
        }

        var d30 = Reacao.Catalogs.Materials.TimberClasses.D30;
        // J do retângulo (b ≤ h) pela fórmula de Roark (Young e Budynas, Roark's Formulas, 7. ed., Tabela 10.7, caso 4).
        Section Rectangle(double b, double h) => new($"{b * 100:0}x{h * 100:0}", b * h, b * h * h * h / 12, h * b * b * b / 12,
            b * b * b * h * (1.0 / 3 - 0.21 * b / h * (1 - Math.Pow(b / h, 4) / 12)));
        Section[] wood = [Rectangle(0.15, 0.15), Rectangle(0.12, 0.20), Rectangle(0.15, 0.20), Rectangle(0.08, 0.25), Rectangle(0.10, 0.30), Rectangle(0.06, 0.12), Rectangle(0.075, 0.15)];
        Check("madeira", Frame(i => wood[i - 1], d30.ToCoreMaterial(d30.E0Mean / 16)), 7);

        static Reacao.Catalogs.Profiles.CatalogProfile P(string name) => Reacao.Catalogs.Profiles.ProfileCatalogs.FindAll(name).First();
        Section Composite(string profile, Reacao.Catalogs.Profiles.CompositeArrangement arrangement, Reacao.Catalogs.Profiles.CompositeConnection connection, Reacao.Catalogs.Profiles.CompositeData data) =>
            Reacao.Editor.Catalog.CompositeReferences.ToSection(new(P(profile), arrangement, connection, data));
        var battens = new Reacao.Catalogs.Profiles.CompositeData { Separation = 20, BattenWidth = 100, BattenHeight = 150, BattenThickness = 8, BattenSpacing = 600 };
        Section[] steel =
        [
            Composite("U 152 x 12,2", Reacao.Catalogs.Profiles.CompositeArrangement.DoubleBox, Reacao.Catalogs.Profiles.CompositeConnection.Welded, new()),
            Composite("U 203 x 17,1", Reacao.Catalogs.Profiles.CompositeArrangement.DoubleI, Reacao.Catalogs.Profiles.CompositeConnection.Welded, new()),
            Composite("U 152 x 12,2", Reacao.Catalogs.Profiles.CompositeArrangement.DoubleI, Reacao.Catalogs.Profiles.CompositeConnection.Welded, new()),
            Composite("U 254 x 22,8", Reacao.Catalogs.Profiles.CompositeArrangement.DoubleI, Reacao.Catalogs.Profiles.CompositeConnection.Welded, new()),
            Composite("U 254 x 22,8", Reacao.Catalogs.Profiles.CompositeArrangement.DoubleBox, Reacao.Catalogs.Profiles.CompositeConnection.Welded, new()),
            Composite("L 50,80 x 4,76", Reacao.Catalogs.Profiles.CompositeArrangement.DoubleTee, Reacao.Catalogs.Profiles.CompositeConnection.BattenPlates, battens with { Separation = 8 }),
            Composite("W 150 x 13,0", Reacao.Catalogs.Profiles.CompositeArrangement.DoubleCross, Reacao.Catalogs.Profiles.CompositeConnection.Welded, new()),
        ];
        Check("compostos", Frame(i => steel[i - 1], Reacao.Catalogs.Materials.SteelGrades.MR250.ToCoreMaterial()), 7);

        Assert.True(bad.Count == 0, $"{bad.Count} contas não fecham ({string.Join("; ", counts)}):\n" + string.Join("\n", bad.Take(60)));
        Assert.True(evaluated >= 65 && utilizations >= 25, $"poucas contas refeitas: {string.Join("; ", counts)}");
    }

    [GeneratedRegex(@"<h3>(?<h3>.*?)</h3>|<summary>(?<summary>.*?)</summary>(?:<p class=""formula"">(?<formula>.*?)</p>)?(?:<table>(?<table>(?:(?!</table>).)*)</table>)?", RegexOptions.Singleline)]
    private static partial Regex BlockRegex();

    [GeneratedRegex(@"<tr><td>(.*?)</td><td>(.*?)</td>")]
    private static partial Regex RowRegex();

    [GeneratedRegex(@"\(([0-9]+,[0-9]+)\)\s*$")]
    private static partial Regex UtilRegex();

    [GeneratedRegex(@"^-?[0-9]+(\.[0-9]+)?([eE][-+]?[0-9]+)?")]
    private static partial Regex NumberRegex();

    [GeneratedRegex(@"^[0-9.eE+\-*/^()√]+$")]
    private static partial Regex ExpressionRegex();
}
