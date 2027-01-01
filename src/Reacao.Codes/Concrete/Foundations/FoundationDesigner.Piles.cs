using System.Globalization;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete.Foundations;

// Estaca com tipo, comprimento e sondagem gravados: capacidade pelo solo e fuste (NBR 6122:2019, 6.2.1.2.1, 8.2.1.2 e 8.6.3).
public static partial class FoundationDesigner
{
    private const double PileSteel = 420_000; // kN/m²: CA-50 a 2 ‰, na compressão centrada

    private static MemberCheckResult WithPile(Foundation f, MemberCheckResult result, IReadOnlyList<FoundationLoad> loads, ConcreteCriteria criteria)
    {
        if (f.Kind != FoundationKind.PileCap || f.Pile is not { } pile || f.PileDiameter is not { } diameter || result.Checks.Count == 0)
            return result;
        var ptBr = CultureInfo.GetCultureInfo("pt-BR");
        var (checks, notes) = (result.Checks.ToList(), result.Notes.ToList());
        var (oa, ob) = OffsetAxes(f);
        var at = f.Piles!.Select(p => (X: p.X + oa, Y: p.Y + ob)).ToArray();
        var (cx, cy, weight, area) = (at.Average(p => p.X), at.Average(p => p.Y), WeightOf(f), Math.PI * diameter * diameter / 4);
        double[]? Reactions(FoundationLoad l, double share)
        {
            var (ma, mb) = l.AtBase(f.H);
            try { return PileCap.Reactions(at, l.N + share * (weight + l.PedestalWeight), mb - l.N * cy, ma - l.N * cx); }
            catch (ArgumentException) { return null; } // momento fora da linha das estacas: já reprova em ESTACAS
        }

        List<(FoundationLoad Load, double Max, double Min)> Of(bool ultimate, double share) =>
            [.. loads.Where(l => l.Ultimate == ultimate).Select(l => (Load: l, R: Reactions(l, share))).Where(x => x.R is not null).Select(x => (x.Load, x.R!.Max(), x.R!.Min()))];

        var service = Of(false, 1);
        var top = (f.FillHeight ?? 0) + f.H;
        if (PileSoilCapacity.Estimate(pile, diameter, top) is { } soil)
        {
            var low = soil.MinBy(m => m.Allowable)!;
            var u = f.PileCapacity!.Value / low.Allowable;
            checks.Add(new("CAPACIDADE_ESTACA", "Carga admissível da estaca pela sondagem", Geotechnical with { Item = "6.2.1.2.1 e 8.2.1.2" }, "", 0, u,
                Step("CAPACIDADE_ESTACA", "Carga admissível gravada contra a menor dos dois métodos", "Radm ≤ mín(Padm)", u,
                [
                    Sym("Radm", f.PileCapacity.Value, "kN", "carga admissível gravada no bloco"), Sym("L", pile.Length, "m", "comprimento da estaca abaixo do bloco"),
                    Sym("z", top, "m", "profundidade do topo da estaca na sondagem (aterro mais a altura do bloco)"),
                    .. soil.SelectMany(m => new[] { Sym($"Rp ({m.Method})", m.Tip, "kN", "resistência de ponta"), Sym($"Rl ({m.Method})", m.Shaft, "kN", "atrito lateral"),
                        Sym($"Padm ({m.Method})", m.Allowable, "kN", "carga admissível, com fator global 2") }),
                ])));
            if (service.Count > 0 && service.MinBy(x => x.Min) is { Min: < -1e-3 } pulled)
            {
                var hold = soil.Min(m => m.Shaft) / 2;
                checks.Add(new("TRACAO_ESTACA", "Tração na estaca pelo atrito lateral", Geotechnical with { Item = "6.2.1.2.1" }, pulled.Load.Combination, 0, -pulled.Min / hold,
                    Step("TRACAO_ESTACA", "Maior tração de serviço contra o atrito lateral com fator global 2", "−Rmín ≤ Rl/2", -pulled.Min / hold,
                        Sym("Rmín", pulled.Min, "kN", "menor reação (negativa: tração)"), Sym("Rl/2", hold, "kN", "menor dos dois métodos"))));
            }
        }
        else
            notes.Add(new(CriteriaIssueKind.Error, "SONDAGEM_CURTA", string.Format(ptBr,
                "A ponta da estaca fica a {0:0.##} m do terreno e a sondagem vai até {1} m: ela precisa passar ao menos 1 m da ponta. A capacidade pelo solo não foi verificada.",
                top + pile.Length, pile.Spt.Count), Geotechnical with { Item = "8.2.1.2" }));

        var ultimate = Of(true, 1.4);
        if (PileSoilCapacity.Shaft(pile.Type, criteria.Exposure) is not { } shaft)
            notes.Add(new(CriteriaIssueKind.Note, "FUSTE_PRE_MOLDADO", "Estaca pré-moldada: a resistência do fuste vem das curvas de interação do fabricante e não é verificada aqui.", Geotechnical with { Item = "8.6.5" }));
        else if (ultimate.Count > 0 && ultimate.MaxBy(x => x.Max) is { Max: > 0 } worst)
        {
            var (fcd, stress) = (0.85 * shaft.Fck * 1000 / shaft.GammaC, service.Count > 0 ? Math.Max(0, service.Max(x => x.Max)) / area / 1000 : double.PositiveInfinity);
            var resists = area * (fcd + shaft.MaxRatio * (PileSteel - fcd));
            var plain = stress <= shaft.PlainStress;
            var steel = Math.Max(0.004 * area, plain ? 0 : (worst.Max - fcd * area) / (PileSteel - fcd));
            var pull = Math.Max(0, -Of(true, FavorableWeight).Select(x => x.Min).DefaultIfEmpty(0).Min());
            var tension = StrutAndTie.TieSteel(pull);
            checks.Add(new("FUSTE_ESTACA", "Fuste da estaca à compressão", Geotechnical with { Item = "8.6.3 e Tabela 4" }, worst.Load.Combination, 0, worst.Max / resists,
                Step("FUSTE_ESTACA", "Compressão centrada no fuste com a taxa máxima de armadura", "Nd ≤ 0,85·fcd·Ac + As,máx·(σs − 0,85·fcd)", worst.Max / resists,
                    Sym("Nd", worst.Max, "kN", "estaca mais comprimida no ELU, com 1,4 do peso do bloco"), Sym("fck", shaft.Fck, "MPa", "concreto da Tabela 4 para o tipo de estaca e a agressividade"),
                    Sym("γc", shaft.GammaC, "", "Tabela 4"), Sym("σ", stress, "MPa", "tensão de serviço no fuste"),
                    Sym("σlim", shaft.PlainStress, "MPa", "até ela vai só a armadura mínima; zero: sempre calculada"), Sym("As,máx", shaft.MaxRatio * area * 1e4, "cm²", "taxa máxima"),
                    Sym("As,c", steel * 1e4, "cm²", "armadura do fuste à compressão, com a mínima de 0,4 %"), Sym("As,t", tension * 1e4, "cm²", "armadura do fuste à tração, Rt,d/fyd"))));
            var (need, length) = (Math.Max(steel, tension), plain && pull <= 1e-3 && double.IsFinite(shaft.BarLength)
                ? string.Format(ptBr, "nos {0:0.#} m de cima ao menos, contando a ligação com o bloco", Math.Min(shaft.BarLength, pile.Length)) : "até onde a carga pedir, a estaca toda se não houver conta");
            notes.Add(new(CriteriaIssueKind.Note, "ARMADURA_FUSTE", string.Format(ptBr,
                "Armadura longitudinal da estaca: {0:0.##} cm², {1}.{2} Momento e cortante na cabeça da estaca, flambagem em solo mole e o efeito de grupo não entram nesta conta.", need * 1e4, length,
                pull > 1e-3 ? " Com tração, verifique a fissuração ou escolha as barras com 2 mm a menos no diâmetro (8.6.2)." : ""), Geotechnical with { Item = "8.6.3 e Tabela 4" }));
        }

        return result with { Checks = checks, Notes = notes };
    }
}
