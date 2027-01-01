using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

public sealed partial class ConcreteMemberDesigner
{
    /// <summary>
    /// Armadura editada (formato 26) contra a necessária: sem isso, a barra com menos aço que o cálculo pede saía como
    /// "atende", porque as verificações comparam a armadura necessária com a máxima. Viga: a face tracionada de cada
    /// flexão (My positivo traciona a de baixo) e a comprimida com As', e os estribos (Asw/s de todos os ramos); pilar: a
    /// longitudinal toda. Só entra o que foi gravado.
    /// </summary>
    /// <summary>
    /// As da faixa mais comprimida do pilar-parede (15.9.3) levada à lâmina inteira, m²: as barras vão distribuídas iguais
    /// ao longo dos lados maiores, e o vento ou o sismo trocam a ponta mais comprimida. NaN sem a verificação.
    /// </summary>
    internal static double WallSteel(MemberCheck wall, Member m) =>
        (wall.Trail.Symbols.FirstOrDefault(s => s.Name == "As,faixa/m")?.Value ?? double.NaN) / 1e4
        * (m.Section.Bounds is { } b ? Math.Max(b.YMax - b.YMin, b.ZMax - b.ZMin) : double.NaN);

    private static MemberCheckResult WithAdopted(StructuralModel model, Member m, MemberCheckResult result, IReadOnlyList<MemberCheck> flexures)
    {
        if (model.Reinforcements.FirstOrDefault(r => r.Member == m.Id) is not { } saved || result.Checks.Count == 0)
            return result;
        static double Area(BarSet? set) => set is null ? double.NaN : set.Count * Math.PI * set.Diameter * set.Diameter / 4;
        static double Cm2(MemberCheck c, string name) => (c.Trail.Symbols.FirstOrDefault(s => s.Name == name)?.Value ?? double.NaN) / 1e4;
        var worst = (U: 0.0, Need: 0.0, Have: 0.0, What: "", Check: (MemberCheck?)null);
        void Compare(MemberCheck c, double need, double have, string what)
        {
            if (!double.IsFinite(have) || !(need > 0))
                return;
            var u = have > 0 ? need / have : double.PositiveInfinity;
            if (u > worst.U)
                worst = (u, need, have, what, c);
        }

        // As duas faces da viga, e não só a da flexão que governa.
        var (bottomNeed, topNeed) = (0.0, 0.0);
        foreach (var c in flexures)
        {
            var bottom = (c.Forces?.My ?? 0) >= 0;
            var (tension, compression) = (Cm2(c, "As"), Cm2(c, "As'"));
            if (double.IsFinite(tension)) (bottomNeed, topNeed) = bottom ? (Math.Max(bottomNeed, tension), topNeed) : (bottomNeed, Math.Max(topNeed, tension));
            if (double.IsFinite(compression)) (bottomNeed, topNeed) = bottom ? (bottomNeed, Math.Max(topNeed, compression)) : (Math.Max(bottomNeed, compression), topNeed);
        }

        foreach (var c in result.Checks.Where(c => c.Id != "FLEXAO").Concat(flexures))
        {
            if (c.Id == "FLEXO_COMPRESSAO")
                Compare(c, Cm2(c, "As"), Area(saved.Longitudinal), "longitudinal do pilar");
            else if (c.Id == "PILAR_PAREDE")
                Compare(c, WallSteel(c, m), Area(saved.Longitudinal), "longitudinal do pilar-parede (faixa mais comprimida em toda a lâmina)");
            else if (c.Id == "FLEXAO")
            {
                var bottom = (c.Forces?.My ?? 0) >= 0;
                Compare(c, Cm2(c, "As"), Area(bottom ? saved.Bottom : saved.Top), bottom ? "inferior" : "superior");
                Compare(c, Cm2(c, "As'"), Area(bottom ? saved.Top : saved.Bottom), bottom ? "superior (compressão)" : "inferior (compressão)");
            }
            else if (c.Id == "MONTAGEM")
            {
                Compare(c, Cm2(c, "As"), Area(saved.Bottom), "inferior (peça pré-moldada na montagem)");
                if (saved.Stirrups is { } s)
                    Compare(c, Cm2(c, "Asw/s"), s.Legs * Math.PI * s.Diameter * s.Diameter / 4 / s.Spacing, "estribos (por metro, peça pré-moldada na montagem)");
            }
            else if (c.Id == "INTERFACE_CAPA" && saved.Stirrups is { } seam)
                Compare(c, Cm2(c, "As/s"), seam.Legs * Math.PI * seam.Diameter * seam.Diameter / 4 / seam.Spacing, "estribos (por metro, contato com a capa)");
            else if (c.Id == "VIGA_PAREDE")
            {
                double Raw(string name) => c.Trail.Symbols.First(s => s.Name == name).Value;
                Compare(c, Raw("As"), Area(saved.Bottom), "inferior (tirante da viga-parede)");
                if (c.Trail.Symbols.FirstOrDefault(s => s.Name == "As,sup") is { } upper)
                    Compare(c, upper.Value, Area(saved.Top), "superior (tirante da viga-parede no apoio)");
                if (saved.Stirrups is { } mesh)
                    Compare(c, Raw("As,malha"), Math.PI * mesh.Diameter * mesh.Diameter / 4 / mesh.Spacing, "estribos (um ramo, por metro, na malha da viga-parede)");
            }
            else if (c.Id == "FURO_BANZOS.nbr6118")
            {
                Compare(c, Cm2(c, "As,inf"), Area(saved.Bottom), "inferior (banzo da abertura)");
                Compare(c, Cm2(c, "As,sup"), Area(saved.Top), "superior (banzo da abertura)");
            }
            else if (c.Id == "CORTANTE" && saved.Stirrups is { } st)
                Compare(c, Cm2(c, "Asw/s"), st.Legs * Math.PI * st.Diameter * st.Diameter / 4 / st.Spacing, "estribos (por metro)");
            else if (c.Id == "TORCAO" && saved.Stirrups is { } tie && Cm2(c, "Aramo/s") is var ram && double.IsFinite(ram))
                Compare(c, ram, Math.PI * tie.Diameter * tie.Diameter / 4 / tie.Spacing, "estribos do pilar (um ramo, por metro, com a torção)");
            else if (c.Id == "TORCAO" && saved.Stirrups is { } hoop && result.Checks.FirstOrDefault(k => k.Id == "CORTANTE") is { } shear)
                // 17.7.2.3: o ramo externo leva a sua parte da cortante e a torção inteira.
                // A mínima já foi cobrada em CORTANTE e vale para a soma dos ramos (17.5.1.2).
                Compare(c, Cm2(shear, "Asw,calc/s") / hoop.Legs + Cm2(c, "A90/s"), Math.PI * hoop.Diameter * hoop.Diameter / 4 / hoop.Spacing, "estribos (um ramo externo, por metro, com a torção)");
            if (c.Id == "TORCAO" && Cm2(c, "Asl,face") is var face && double.IsFinite(face))
            {
                // 17.7.1.2: Asl soma-se à da flexão na face tracionada (no banzo comprimido 17.7.1.3 permite reduzir; aqui
                // não reduz). shortcut: soma o maior As de flexão da face com a Asl do maior TSd, mesmo em seções
                // diferentes (a favor da segurança); trocar pela soma seção a seção se reprovar barra boa.
                Compare(c, bottomNeed + face, Area(saved.Bottom), "inferior (flexão com a longitudinal de torção)");
                Compare(c, topNeed + face, Area(saved.Top), "superior (flexão com a longitudinal de torção)");
            }
        }

        if (worst.Check is not { } governing)
            return result;
        var check = new MemberCheck("ARMADURA_ADOTADA", "Armadura editada", governing.Reference, governing.Combination, governing.X, worst.U,
            Step("ARMADURA_ADOTADA", $"Armadura editada contra a necessária ({worst.What})", "As,nec ≤ As,adot", worst.U,
                Sym("As,nec", worst.Need * 1e4, worst.What.StartsWith("estribos") ? "cm²/m" : "cm²", $"necessária na verificação {governing.Id}"),
                Sym("As,adot", worst.Have * 1e4, worst.What.StartsWith("estribos") ? "cm²/m" : "cm²", "gravada na barra")))
        { Forces = governing.Forces };
        return result with { Checks = [.. result.Checks, check] };
    }
}
