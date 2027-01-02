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
        var (lateral, lateralNote, lateralSteel) = Lateral();
        if (lateral is not null || lateralNote is not null)
            notes.RemoveAll(n => n.Id == "DESLIZAMENTO");
        if (lateralNote is not null)
            notes.Add(lateralNote);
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
            if (lateral is not null)
                checks.Add(lateral);
            var (need, length) = (Math.Max(Math.Max(steel, tension), double.IsFinite(lateralSteel) ? lateralSteel : 0), plain && pull <= 1e-3 && lateralSteel <= steel && double.IsFinite(shaft.BarLength)
                ? string.Format(ptBr, "nos {0:0.#} m de cima ao menos, contando a ligação com o bloco", Math.Min(shaft.BarLength, pile.Length)) : "até onde a carga pedir, a estaca toda se não houver conta");
            notes.Add(new(CriteriaIssueKind.Note, "ARMADURA_FUSTE", string.Format(ptBr,
                "Armadura longitudinal da estaca: {0:0.##} cm², {1}.{2} {3}lambagem em solo mole e o efeito de grupo na carga vertical não entram nesta conta.", need * 1e4, length,
                pull > 1e-3 ? " Com tração, verifique a fissuração ou escolha as barras com 2 mm a menos no diâmetro (8.6.2)." : "", lateral is null ? "F" : "O momento da força horizontal já está somado. F"), Geotechnical with { Item = "8.6.3 e Tabela 4" }));
        }

        return result with { Checks = checks, Notes = notes };

        // Força horizontal entre as estacas verticais, todas iguais e presas no bloco, na da fila da frente; sem o empuxo passivo no bloco.
        (MemberCheck? Check, CriteriaIssue? Note, double Steel) Lateral()
        {
            static double H(FoundationLoad l) => Math.Sqrt(l.Ha * l.Ha + l.Hb * l.Hb);
            var favorable = Of(true, FavorableWeight);
            if (ultimate.Count == 0 || ultimate.Max(x => H(x.Load)) is var most && most < 1e-6)
                return default;
            // nh do pior metro entre o topo da estaca e dez diâmetros abaixo, onde o solo responde.
            var first = Math.Max((int)Math.Floor(top + 1e-9), 1);
            var near = pile.Spt.Skip(first - 1).Take((int)Math.Ceiling(10 * diameter) + 1).ToList();
            if (near.Count == 0)
                return (null, new(CriteriaIssueKind.Error, "ESTACA_HORIZONTAL", string.Format(ptBr, "Força horizontal de até {0:0.#} kN no bloco: a sondagem não chega ao topo das estacas, e o momento delas não foi calculado.", most), Geotechnical), 0);
            var rate = near.Min(PileLateral.SubgradeRate);
            var shaft = PileSoilCapacity.Shaft(pile.Type, criteria.Exposure);
            var concrete = new ConcreteDesignParameters(shaft?.Fck ?? 40) { GammaC = shaft?.GammaC ?? 1.4 };
            var stiffness = Reacao.Catalogs.Materials.Concrete.FromFck(concrete.FckMPa).SecantModulus * Math.PI * Math.Pow(diameter, 4) / 64;
            (double H, double T, double Moment, double? Displacement, double Multiplier) Front(FoundationLoad l)
            {
                var (share, pm) = PileLateral.Front(at, diameter, l.Ha, l.Hb);
                var (t, m, y) = PileLateral.Fixed(H(l) * share, pile.Length, stiffness, rate * pm);
                return (H(l) * share, t, m, y, pm);
            }

            var worst = ultimate.MaxBy(x => Front(x.Load).Moment);
            var (hd, t, moment, _, pm) = Front(worst.Load);
            var moved = service.Select(x => Front(x.Load).Displacement).Max();
            if (at.SelectMany((p, i) => at.Skip(i + 1).Select(q => Math.Sqrt((p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y)))).DefaultIfEmpty(double.MaxValue).Min() < 3 * diameter - 1e-6)
                notes.Add(new(CriteriaIssueKind.Note, "ESTACAS_PROXIMAS", "Estacas a menos de 3 diâmetros entre eixos: na conta da força horizontal, a perda de apoio do solo passa dos fatores da AASHTO, que começam em 3 diâmetros, pelas curvas de estacas próximas. Afastá-las reduz o momento.", Geotechnical));
            if (shaft is not { } s)
                return (null, new(CriteriaIssueKind.Note, "ESTACA_HORIZONTAL", string.Format(ptBr,
                    "Força horizontal: Hd = {0:0.#} kN na estaca da frente e Md = {1:0.#} kN·m no topo dela, pela sondagem. Confira na curva do fabricante, com Nd de {2:0} a {3:0} kN.",
                    hd, moment, favorable.Min(x => x.Min), ultimate.Max(x => x.Max)), Geotechnical with { Item = "8.6.5" }), 0);
            // Centro das barras a 8 cm da face, ou a um quarto do diâmetro nas estacas finas.
            var edge = Math.Min(0.08, diameter / 4);
            var forces = ultimate.Concat(favorable).SelectMany(x => new[] { x.Max, x.Min }.Select(n => (n, Front(x.Load).Moment))).Distinct().ToList();
            var highest = s.MaxRatio * area;
            var steel = PileLateral.Steel(diameter, edge, concrete, forces, 0.004 * area, highest);
            var u = steel / highest;
            // Estribos sem a parcela do concreto, com z = 0,9·d e d até o centro das barras tracionadas do círculo.
            var ties = hd / (0.9 * (diameter / 2 + 2 * (diameter / 2 - edge) / Math.PI) * 435_000);
            return (new("FLEXAO_ESTACA", "Força horizontal nas estacas: flexão composta do fuste", Geotechnical with { Item = "8.6.3 e Tabela 4" }, worst.Load.Combination, 0, u,
                Step("FLEXAO_ESTACA", "Armadura do fuste com o momento no topo, contra a taxa máxima", "As ≤ As,máx, com Md = 0,93·Hd·T e T = (E·I/(Pm·nh))^(1/5)", u,
                    Sym("Hd", hd, "kN", "força horizontal de cálculo na estaca da fila da frente, a que mais recebe"), Sym("Pm", pm, "", "redução da reação do solo nela pela proximidade das outras (AASHTO LRFD, 2020, 10.7.2.4)"), Sym("nh", rate, "kN/m³", "menor valor da sondagem até dez diâmetros abaixo do topo"),
                    Sym("T", t, "m", "comprimento elástico (Matlock e Reese)"), Sym("L", pile.Length, "m", "comprimento da estaca; abaixo de 4T, Md até 2·Hd·L/3"),
                    Sym("Md", moment, "kN·m", "momento no topo, com o giro preso no bloco"), Sym("yk", (moved ?? double.NaN) * 1000, "mm", "deslocamento do topo em serviço"),
                    Sym("c'", edge * 100, "cm", "da face ao centro das barras"), Sym("As", steel * 1e4, "cm²", "armadura longitudinal com a pior normal"),
                    Sym("As,máx", highest * 1e4, "cm²", "taxa máxima"), Sym("Asw/s", ties * 1e4, "cm²/m", "estribos para toda a cortante Hd"))), null, steel);
        }
    }
}
