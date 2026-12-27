using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Codes.Design;

namespace Reacao.Codes.Concrete.Foundations;

public static partial class FoundationDesigner
{
    /// <summary>
    /// Sapata isolada flexível, h &lt; (a − ap)/3 (ABNT NBR 6118:2023, 22.6.2.3): trabalha como laje. Por combinação última com
    /// <paramref name="ndEq"/> = σmáx·a·b (os momentos já na pressão, tomada em toda a base, como na rígida):
    /// flexão em cada direção na seção a 0,15 do lado do pilar para dentro da face (CEB-70, em Bastos, "Sapatas de fundação", UNESP, 2023),
    /// força cortante de laje a d/2 da face (19.4.1 e 17.4.1.2.1) e punção (19.5) em <see cref="FlexiblePunching"/>.
    /// </summary>
    private static MemberCheck[] FlexibleFooting(FootingData f, FoundationLoad l, double ndEq, ConcreteDesignParameters concrete)
    {
        var p = ndEq / (f.A * f.B);
        var perMeter = SlabMinimumSteel.PerMeter(SlabSteelPosition.PositiveTwoWay, f.H, Math.Min(f.D, 0.999 * f.H), concrete);
        (double M, double As, double X, double V, double VRd) Direction(double length, double width, double side)
        {
            var arm = (length - side) / 2 + 0.15 * side;
            var m = p * width * arm * arm / 2;
            var steel = double.PositiveInfinity;
            var x = double.PositiveInfinity;
            try
            {
                var r = RectangularBeamFlexure.DesignSingly(width, f.H, f.D, m, concrete);
                (steel, x) = (Math.Max(r.AsRequired, perMeter * width), r.X / r.XLimit);
            }
            catch (ArgumentException) { } // pede armadura de compressão: reprova
            var v = p * width * Math.Max((length - side) / 2 - f.D / 2, 0);
            return (m, steel, x, v, SlabShear.VRd1(width, f.D, double.IsFinite(steel) ? steel : 0, concrete));
        }

        var (a, b) = (Direction(f.A, f.B, f.Ap), Direction(f.B, f.A, f.Bp));
        double Rho(double steel, double width) => double.IsFinite(steel) ? steel / (width * f.D) : 0;
        var (ma, mb) = l.AtBase(f.H);
        var z = FlexiblePunching(l.N, ma, mb, f, Rho(a.As, f.B), Rho(b.As, f.A), concrete);
        var (ux, uv) = (Math.Max(a.X, b.X), Math.Max(a.V / a.VRd, b.V / b.VRd));
        double Cm2(double v) => double.IsFinite(v) ? v * 1e4 : double.NaN;
        return
        [
            new MemberCheck("FLEXAO_SAPATA", "Flexão da sapata flexível", Norm with { Item = "22.6.2.3 e 17.2.2" }, l.Combination, 0, ux,
                Step("FLEXAO_SAPATA", "Aba em balanço, com a pressão máxima em toda a base", "x ≤ x,lim", ux,
                    Sym("Nd", l.N, "kN", "força normal de cálculo"), Sym("Nd,eq", ndEq, "kN", "σmáx·a·b − 0,9·W, com os momentos"),
                    Sym("d", f.D, "m", "altura útil"), Sym("Md,a", a.M, "kN·m", "momento na direção de a, a 0,15·ap para dentro da face do pilar"),
                    Sym("Md,b", b.M, "kN·m", "momento na direção de b, a 0,15·bp para dentro da face do pilar"),
                    Sym("As,mín", perMeter * 1e4, "cm²/m", "0,67·ρmín·h (22.6.4.1.3 e Tabela 19.1)"),
                    Sym("As,a", Cm2(a.As), "cm²", "flexão na direção de a, com a mínima na largura b"),
                    Sym("As,b", Cm2(b.As), "cm²", "flexão na direção de b, com a mínima na largura a"))),
            new MemberCheck("CORTANTE_SAPATA", "Força cortante da sapata flexível", Norm with { Item = "19.4.1" }, l.Combination, 0, uv,
                Step("CORTANTE_SAPATA", "Seção na largura toda, a d/2 da face do pilar", "VSd ≤ VRd1", uv,
                    Sym("VSd,a", a.V, "kN", "cortante na direção de a"), Sym("VRd1,a", a.VRd, "kN", "resistência sem armadura transversal"),
                    Sym("VSd,b", b.V, "kN", "cortante na direção de b"), Sym("VRd1,b", b.VRd, "kN", "resistência sem armadura transversal"))),
            new MemberCheck("PUNCAO_SAPATA", "Punção da sapata flexível", Norm with { Item = "19.5" }, l.Combination, 0, z.Utilization,
                Step("PUNCAO_SAPATA", z.Distance > 0 ? "Contorno crítico até 2d do pilar" : "Contorno do pilar", "τSd ≤ τRd", z.Utilization,
                    Sym("s", z.Distance, "m", "distância do contorno à face do pilar"), Sym("u", z.Perimeter, "m", "perímetro do contorno"),
                    Sym("FSd,red", z.Force, "kN", "Nd menos a reação do solo dentro do contorno"), Sym("τSd", z.TauSd, "kPa", "com os momentos na base"),
                    Sym("τRd", z.TauRd, "kPa", z.Distance > 0 ? "τRd1·2d/s, sem armadura de punção (19.5.3.2)" : "τRd2 (19.5.3.1)"))),
        ];
    }

    /// <summary>
    /// Punção de sapata sem armadura: τRd2 na face do pilar (19.5.3.1) e τRd1 (19.5.3.2) nos contornos até 2d. Com o balanço
    /// menor que 2d o contorno C' cai fora da base, e os mais próximos podem governar porque a reação do solo dentro deles é menor: a
    /// distância s que dá o maior aproveitamento, com τRd1 aumentada por 2d/s (EN 1992-1-1, 6.4.4(2); mesma regra em Bastos, "Sapatas de fundação", eq. 1.21).
    /// </summary>
    internal static (double Utilization, double Distance, double Perimeter, double Force, double TauSd, double TauRd) FlexiblePunching(double nd,
        double ma, double mb, FootingData f, double rhoA, double rhoB, ConcreteDesignParameters concrete)
    {
        var (k1, k2) = (Punching.K(f.Ap / f.Bp), Punching.K(f.Bp / f.Ap));
        var tauRd1 = Punching.TauRd1(f.D, rhoA, rhoB, concrete);
        var far = Math.Min(2 * f.D, Math.Min(f.A - f.Ap, f.B - f.Bp) / 2);
        return Enumerable.Range(0, 41).Select(i =>
        {
            var s = far * i / 40;
            var u = Punching.Perimeter(f.Ap, f.Bp, s);
            var inside = f.Ap * f.Bp + 2 * (f.Ap + f.Bp) * s + Math.PI * s * s;
            var force = nd * Math.Max(1 - inside / (f.A * f.B), 0);
            // Wp de 19.5.2.2 está escrito para o contorno a 2d: s/2 no lugar de d dá o contorno a s.
            var tau = force / (u * f.D) + (k1 * Math.Abs(ma) / Punching.Wp(f.Ap, f.Bp, s / 2) + k2 * Math.Abs(mb) / Punching.Wp(f.Bp, f.Ap, s / 2)) / f.D;
            var rd = i == 0 ? Punching.TauRd2(concrete) : tauRd1 * 2 * f.D / s;
            return (tau / rd, s, u, force, tau, rd);
        }).MaxBy(x => x.Item1);
    }
}
