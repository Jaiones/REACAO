using Reacao.Codes.Nbr;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>
/// Sorteio das combinações da NBR 8681:2025 contra a enumeração completa. Em modelos pequenos sorteados (até três
/// permanentes, uso, vento em direções alternativas, ponte rolante, temperatura, sismo e as ações de construção: vento da
/// montagem e sobrecarga de montagem), cada caso recebe um efeito
/// sorteado, positivo ou negativo (o "esforço" de uma seção qualquer). O maior e o menor efeito das combinações geradas
/// precisam alcançar os da enumeração completa das expressões da norma (4.3.1.1 normal, 4.3.1.2 especial ou de construção, 4.3.1.3 excepcional e as de serviço de 4.3.2): cada
/// permanente com γ desfavorável ou favorável, cada variável como principal com as demais por ψ0 ou de fora (a que alivia
/// não entra), uma direção de vento de cada vez, e o sismo com as variáveis por ψ2 (ψ0 efetivo). Os coeficientes vêm do
/// próprio <see cref="Nbr8681.Describe"/>: o sorteio confere que nenhuma combinação crítica fica de fora, não os valores
/// das tabelas (esses têm os testes de livro em <see cref="Nbr8681Tests"/>).
/// </summary>
public class Nbr8681PropertyTests
{
    private static readonly Nbr8681 Code = Nbr8681.Edition2025;

    private static double Coef(CaseCoefficients c, string symbol) => c.Coefficients.Single(x => x.Symbol == symbol).Value;

    [Fact]
    public void Envoltoria_das_combinacoes_geradas_alcanca_a_enumeracao_completa()
    {
        var r = new Random(20261233);
        var bad = new List<string>();
        var permanentClasses = new[] { "pp-metalica", "construtivos-gerais", "pp-moldada-no-local" };
        for (var i = 0; i < 120; i++)
        {
            var model = new StructuralModel();
            model.Criteria = new ProjectCriteria { Code = Code.Id, Level = CriteriaLevel.Advanced };
            var permanents = Enumerable.Range(0, r.Next(1, 4)).Select(k => model.AddLoadCase(new LoadCase($"G{k}") { Nature = LoadNature.Permanent, GammaClass = permanentClasses[k] })).ToList();
            var variables = new List<List<LoadCase>>(); // cada ação: alternativas (uma de cada vez)
            var windAction = -1;
            if (r.Next(4) > 0)
                variables.Add([model.AddLoadCase(new LoadCase("Q") { Nature = LoadNature.Variable, PsiClass = "uso-com-predominancia" })]);
            if (r.Next(4) > 0)
            {
                var winds = Enumerable.Range(0, r.Next(1, 5)).Select(k => model.AddLoadCase(new LoadCase($"V{k}") { Nature = LoadNature.Wind })).ToList();
                if (winds.Count > 1)
                    model.AddLoadGroup("Vento", LoadGroupRelation.Alternative, [.. winds]);
                windAction = variables.Count;
                variables.Add(winds);
            }

            if (r.Next(3) == 0)
                variables.Add([model.AddLoadCase(new LoadCase("PR") { Nature = LoadNature.Variable, PsiClass = Nbr8681.CraneRunwayPsi })]);
            if (r.Next(4) == 0)
                variables.Add([model.AddLoadCase(new LoadCase("T") { Nature = LoadNature.Temperature })]);
            var seismic = r.Next(3) == 0 ? model.AddLoadCase(new LoadCase("E") { Nature = LoadNature.Seismic }) : null;
            // Construção (montagem): vento da etapa e sobrecarga de montagem, só nas combinações especiais ou de construção.
            var specials = new List<LoadCase>();
            if (r.Next(3) == 0)
                specials.Add(model.AddLoadCase(new LoadCase("VM") { Nature = LoadNature.Wind, Occurrence = LoadOccurrence.SpecialOrConstruction }));
            if (r.Next(3) == 0)
                specials.Add(model.AddLoadCase(new LoadCase("QM") { Nature = LoadNature.Variable, Occurrence = LoadOccurrence.SpecialOrConstruction, PsiClass = "uso-com-predominancia" }));

            var set = Code.Generate(model, model.Criteria);
            if (set.Issues.Any(x => x.Kind == CriteriaIssueKind.Error))
            {
                bad.Add($"#{i}: {string.Join("; ", set.Issues.Select(x => x.Message))}");
                continue;
            }

            var coef = Code.Describe(model, model.Criteria).ToDictionary(c => c.Case);
            for (var trial = 0; trial < 20; trial++)
            {
                var effect = model.LoadCases.ToDictionary(c => c, _ => r.NextDouble() * 20 - 10);
                double Of(GeneratedCombination c) => c.Terms.Sum(t => t.Factor * effect[t.Case]);
                foreach (var sign in new[] { 1.0, -1.0 })
                {
                    double E(LoadCase c) => sign * effect[c];
                    double Perm(string column) => permanents.Sum(g => Math.Max(Coef(coef[g], $"γg ({column}, desfavorável)") * E(g), Coef(coef[g], $"γg ({column}, favorável)") * E(g)));

                    // Normal: principal p (ou nenhuma), as demais por ψ0 só se pioram; cada ação na sua melhor direção.
                    double Best(List<LoadCase> action, Func<LoadCase, double> f) => Math.Max(0, action.Max(f));
                    double Gq(LoadCase c) => Coef(coef[c], "γq (normal)");
                    var companions = variables.Select(a => Best(a, c => Gq(c) * Coef(coef[c], "ψ0") * E(c))).ToList();
                    var normal = Perm("normal") + Enumerable.Range(-1, variables.Count + 1).Max(p =>
                        Enumerable.Range(0, variables.Count).Sum(j => j == p ? Best(variables[j], c => Gq(c) * E(c)) : companions[j]));
                    var generated = set.Combinations.Where(c => c.Kind == CombinationKind.UltimateNormal).Select(c => sign * Of(c)).DefaultIfEmpty(double.NegativeInfinity).Max();
                    if (generated < normal - 1e-9 * Math.Max(1, Math.Abs(normal)))
                        bad.Add($"#{i}.{trial} {(sign > 0 ? "máx" : "mín")} normal: gerado {generated:0.###}, enumeração {normal:0.###} ({string.Join(" ", model.LoadCases.Select(c => c.Name))})");
                    if (generated > normal + 1e-9 * Math.Max(1, Math.Abs(normal)))
                        bad.Add($"#{i}.{trial} {(sign > 0 ? "máx" : "mín")} normal: gerado {generated:0.###} passa da enumeração {normal:0.###}, combinação fora das expressões da norma");

                    // Serviço (4.3.2): permanentes com 1; rara Q1 + Σψ1·Qj, frequente ψ1·Q1 + Σψ2·Qj, quase permanente Σψ2·Qj.
                    var g = permanents.Sum(E);
                    double Service(string principal, string others) => g + Enumerable.Range(-1, variables.Count + 1).Max(p =>
                        Enumerable.Range(0, variables.Count).Sum(j => Best(variables[j], c => (j == p ? (principal == "1" ? 1 : Coef(coef[c], principal)) : Coef(coef[c], others)) * E(c))));
                    foreach (var (kind, value) in new[]
                    {
                        (CombinationKind.ServiceRare, Service("1", "ψ1")), (CombinationKind.ServiceFrequent, Service("ψ1", "ψ2")),
                        (CombinationKind.ServiceQuasiPermanent, Service("ψ2", "ψ2")),
                    })
                    {
                        var gen = set.Combinations.Where(c => c.Kind == kind).Select(c => sign * Of(c)).DefaultIfEmpty(double.NegativeInfinity).Max();
                        if (Math.Abs(gen - value) > 1e-9 * Math.Max(1, Math.Abs(value)))
                            bad.Add($"#{i}.{trial} {(sign > 0 ? "máx" : "mín")} {kind}: gerado {gen:0.###}, enumeração {value:0.###} ({string.Join(" ", model.LoadCases.Select(c => c.Name))})");
                    }

                    // Especial ou de construção (4.3.1.2): cada ação de construção como principal, com γq especial; as normais por
                    // ψ0 só se pioram, menos o vento do prédio pronto quando a principal é o vento da montagem (um vento de cada vez).
                    var genEsp = set.Combinations.Where(c => c.Kind == CombinationKind.UltimateSpecial).Select(c => sign * Of(c)).DefaultIfEmpty(double.NegativeInfinity).Max();
                    if (specials.Count == 0 && genEsp > double.NegativeInfinity)
                        bad.Add($"#{i}.{trial} combinação especial sem ação de construção");
                    if (specials.Count > 0)
                    {
                        double Gqe(LoadCase c) => Coef(coef[c], "γq (especial)");
                        var esp = Perm("especial") + specials.Max(m => Gqe(m) * E(m) + Enumerable.Range(0, variables.Count)
                            .Where(j => !(m.Nature == LoadNature.Wind && j == windAction)).Sum(j => Best(variables[j], c => Gqe(c) * Coef(coef[c], "ψ0") * E(c))));
                        if (Math.Abs(genEsp - esp) > 1e-9 * Math.Max(1, Math.Abs(esp)))
                            bad.Add($"#{i}.{trial} {(sign > 0 ? "máx" : "mín")} especial: gerado {genEsp:0.###}, enumeração {esp:0.###} ({string.Join(" ", model.LoadCases.Select(c => c.Name))})");
                    }

                    if (seismic is null)
                        continue;
                    // Excepcional com o sismo: γ_f·E (nos dois sentidos, se o gerador der) e as variáveis por ψ2 se pioram.
                    var exc = Perm("excepcional") + Coef(coef[seismic], "γf") * E(seismic)
                        + variables.Sum(a => Best(a, c => Coef(coef[c], "γq (excepcional)") * Coef(coef[c], "ψ2") * E(c)));
                    var genExc = set.Combinations.Where(c => c.Kind == CombinationKind.UltimateExceptional).Select(c => sign * Of(c)).DefaultIfEmpty(double.NegativeInfinity).Max();
                    if (genExc < exc - 1e-9 * Math.Max(1, Math.Abs(exc)))
                        bad.Add($"#{i}.{trial} {(sign > 0 ? "máx" : "mín")} excepcional: gerado {genExc:0.###}, enumeração {exc:0.###} ({string.Join(" ", model.LoadCases.Select(c => c.Name))})");
                }
            }
        }

        Assert.True(bad.Count == 0, string.Join("\n", bad.Take(30)));
    }
}
