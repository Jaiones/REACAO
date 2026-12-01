using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Exemplos tirados da documentação de outros programas (ETABS e RFEM), indicados pelo João. Só entram os que têm
/// os dados de entrada completos; quando a fonte não traz valor de referência, a conferência é com a solução fechada.
/// </summary>
public class ExternalProgramExamplesTests
{
    private readonly ITestOutputHelper _out;

    public ExternalProgramExamplesTests(ITestOutputHelper output) => _out = output;

    /// <summary>
    /// Edifício de 15 pavimentos do exemplo ilustrativo do SP 22 (Bureau of Indian Standards, Explanatory Handbook on
    /// Codes for Earthquake Engineering), reproduzido no manual de exemplos do ETABS indicado pelo João: modelo de
    /// pórtico de cisalhamento com rigidez de 180 480 t/m por andar e massas de 52,43 t·s²/m nos pisos e 40 t·s²/m na
    /// cobertura. Cálculo manual do exemplo: períodos de 1,042; 0,348 e 0,210 s, com massa participante de 83,67%,
    /// 9,15% e 3,18%. O ETABS, com o pórtico completo, dá 1,109; 0,371 e 0,224 s e 83,64%; 9,16% e 3,20%.
    /// </summary>
    [Fact]
    public void Edificio_de_15_pavimentos_do_SP_22_periodos_e_massa_participante()
    {
        const double stiffness = 180480, floorMass = 52.43, roofMass = 40;
        var model = StructuralModel.Plane();
        var material = new Material("andar", stiffness);
        var section = Section.Plane("andar", 1, 0);
        var previous = model.AddPlaneNode(1, 0, 0);
        model.AddSupport(Support.Pinned(previous));
        var masses = new List<NodalMass>();
        for (var i = 1; i <= 15; i++)
        {
            var node = model.AddPlaneNode(i + 1, i, 0);
            model.AddMember(new Member(i, previous, node, section, material, MemberBehavior.Truss));
            model.AddSupport(Support.RollerZ(node));
            masses.Add(new NodalMass(node, i == 15 ? roofMass : floorMass));
            previous = node;
        }

        var modal = ModalAnalysis.Run(model, 3, new ModalOptions { NodalMasses = masses, MaterialMass = false });
        _out.WriteLine(string.Join("; ", modal.Modes.Select(m => $"T = {m.Period:F4} s, massa {100 * m.MassRatio[0]:F2}%")) + " (1,042; 0,348; 0,210 s e 83,67; 9,15; 3,18%)");
        Near(1.042, modal.Modes[0].Period, relative: 1e-3);
        Near(0.348, modal.Modes[1].Period, relative: 2e-3);
        Near(0.210, modal.Modes[2].Period, relative: 3e-3);
        Near(0.8367, modal.Modes[0].MassRatio[0], relative: 1e-3);
        Near(0.0915, modal.Modes[1].MassRatio[0], relative: 3e-3);
        Near(0.0318, modal.Modes[2].MassRatio[0], relative: 1e-2);
    }

    /// <summary>
    /// Pilar do exemplo "Column Buckling" da documentação da API do RFEM 6 (Dlubal), indicado pelo João: HEB 300 de
    /// aço (E = 210 GPa, Iy = 25 170 cm⁴, Iz = 8563 cm⁴) com 10 m, base sem translação e com mola de giro de
    /// 5000 kN·m/rad nos dois eixos, topo sem translação lateral e livre para girar, 1000 kN de compressão, sem
    /// deformação por cortante. O exemplo não publica o resultado; a conferência é com a solução fechada da barra
    /// com mola de giro numa ponta e rótula na outra, tan(kL) = kL/(1 + (kL)²·EI/(c·L)), que fica entre a barra
    /// biarticulada (kL = π) e a engastada e apoiada (kL = 4,493) (Timoshenko e Gere, Theory of Elastic Stability,
    /// 2ª ed., cap. 2, barra com extremidade elasticamente engastada).
    /// </summary>
    [Fact]
    public void Pilar_do_exemplo_do_RFEM_com_mola_de_giro_na_base()
    {
        const double e = 2.1e11, length = 10, spring = 5e6, load = 1e6, iy = 25170e-8, iz = 8563e-8;
        const int n = 16;
        var model = new StructuralModel();
        var material = new Material("S235", e, 0, 8.1e10);
        var section = new Section("HEB 300", 149.1e-4, iy, iz, 185e-8);
        var previous = model.AddNode(1, 0, 0, 0);
        model.AddSupport(new Support(previous, new[] { true, true, true, false, false, true }, new[] { 0, 0, 0, spring, spring, 0 }));
        for (var i = 1; i <= n; i++)
        {
            var node = model.AddNode(i + 1, 0, 0, length * i / n);
            model.AddMember(new Member(i, previous, node, section, material));
            previous = node;
        }

        model.AddSupport(new Support(previous, new[] { true, true, false, false, false, true }));
        var result = BucklingAnalysis.Run(model, new LoadCase("N").Add(new NodalLoad(previous, Fz: -load)), 2);

        double Critical(double inertia)
        {
            // Raiz de tan(x)·(1 + x²·EI/(c·L)) − x entre π e 4,493 (bisseção).
            var ratio = e * inertia / (spring * length);
            double lo = Math.PI + 1e-9, hi = 4.4934;
            for (var it = 0; it < 200; it++)
            {
                var x = 0.5 * (lo + hi);
                if (Math.Tan(x) * (1 + x * x * ratio) - x < 0)
                {
                    lo = x;
                }
                else
                {
                    hi = x;
                }
            }

            return Math.Pow(0.5 * (lo + hi) / length, 2) * e * inertia;
        }

        var weak = Critical(iz);
        var strong = Critical(iy);
        _out.WriteLine($"N crítico: {result.Modes[0].Factor * load / 1000:F1} e {result.Modes[1].Factor * load / 1000:F1} kN (solução fechada {weak / 1000:F1} e {strong / 1000:F1}; biarticulado {Math.PI * Math.PI * e * iz / 1e5:F1} e {Math.PI * Math.PI * e * iy / 1e5:F1})");
        Near(weak, result.Modes[0].Factor * load, relative: 1e-4);
        Near(strong, result.Modes[1].Factor * load, relative: 1e-4);
        Assert.True(weak > Math.PI * Math.PI * e * iz / (length * length));
    }
}
