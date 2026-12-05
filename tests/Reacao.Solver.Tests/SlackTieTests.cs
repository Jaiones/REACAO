using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>Tirantes só de tração: X que afrouxa inteiro sob carga vertical e esticador (issue #102).</summary>
public class SlackTieTests
{
    private const double B = 4, H = 3;

    /// <summary>
    /// Quadro contraventado em X: pilares rotulados na base, viga biarticulada e duas diagonais só de tração.
    /// Sem as diagonais é um mecanismo de deslocamento lateral.
    /// </summary>
    private static StructuralModel BracedBay()
    {
        var model = StructuralModel.Plane();
        var n = new[] { model.AddPlaneNode(1, 0, 0), model.AddPlaneNode(2, 0, H), model.AddPlaneNode(3, B, H), model.AddPlaneNode(4, B, 0) };
        model.AddMember(Frame(1, n[0], n[1]));
        model.AddMember(Frame(2, n[1], n[2], releaseI: true, releaseJ: true));
        model.AddMember(Frame(3, n[3], n[2]));
        model.AddMember(new Member(4, n[0], n[2], PlaneSection, Steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        model.AddMember(new Member(5, n[3], n[1], PlaneSection, Steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        model.AddSupport(Support.Pinned(n[0]));
        model.AddSupport(Support.Pinned(n[3]));
        return model;
    }

    /// <summary>
    /// Só carga vertical: os pilares encurtam, as duas diagonais afrouxam e a direção lateral fica sem carga. A
    /// resposta é a da estática (cada pilar com N = −P, sem deslocamento lateral, diagonais sem esforço); antes a
    /// análise parava com mecanismo.
    /// </summary>
    [Fact]
    public void X_de_tirantes_sob_carga_vertical_nao_e_mecanismo()
    {
        const double p = 100;
        var model = BracedBay();
        var load = new LoadCase("G").Add(new NodalLoad(model.GetNode(2), Fz: -p)).Add(new NodalLoad(model.GetNode(3), Fz: -p));
        var r = LinearStaticAnalysis.Run(model, load);
        Assert.True(r.Equilibrium.IsSatisfied());
        Near(0, r.Displacement(2).Ux, absolute: 1e-9);
        Near(-p * H / EA, r.Displacement(2).Uz);
        Near(-p, r.InternalForcesAt(1, H / 2).N);
        Assert.Equal(0, r.InternalForcesAt(4, 1).N);
        Assert.Equal(0, r.InternalForcesAt(5, 1).N);
        Near(p, r.Reaction(1).Fz);
        Assert.Contains(r.Diagnostics, d => d.Code == "BARRAS_DESLIGADAS");

        // A barra frouxa continua lá: a carga sobre ela (peso) vai para os nós e o equilíbrio fecha.
        const double w = 0.5;
        var d = Math.Sqrt(B * B + H * H);
        load.Add(new MemberUniformLoad(model.GetMember(4), LoadDirection.GlobalZ, -w)).Add(new MemberUniformLoad(model.GetMember(5), LoadDirection.GlobalZ, -w));
        r = LinearStaticAnalysis.Run(model, load);
        Assert.True(r.Equilibrium.IsSatisfied());
        Near(p + w * d, r.Reaction(1).Fz);
        Near(0, r.Displacement(2).Ux, absolute: 1e-9);
        Assert.Equal(0, r.InternalForcesAt(4, 1).N);
        Assert.Equal(0, r.InternalForcesAt(4, 1).Vz);
    }

    /// <summary>
    /// Com carga lateral H no topo, só a diagonal que estica trabalha: N = H·d/b pelo equilíbrio do nó (método dos
    /// nós; Hibbeler, Estática, 12ª ed., seção 6.2), com d a diagonal e b o vão.
    /// </summary>
    [Fact]
    public void Com_carga_lateral_trabalha_a_diagonal_tracionada()
    {
        const double p = 100, h = 10;
        var model = BracedBay();
        var load = new LoadCase("G+V").Add(new NodalLoad(model.GetNode(2), Fx: h, Fz: -p)).Add(new NodalLoad(model.GetNode(3), Fz: -p));
        var r = LinearStaticAnalysis.Run(model, load);
        Assert.True(r.Equilibrium.IsSatisfied());
        Near(h * Math.Sqrt(B * B + H * H) / B, r.InternalForcesAt(4, 1).N);
        Assert.Equal(0, r.InternalForcesAt(5, 1).N);
        Assert.True(r.Displacement(2).Ux > 0);
    }

    /// <summary>
    /// Sem a diagonal que resistiria (só a que comprime), a carga lateral precisa da barra frouxa: é mecanismo de
    /// verdade, e a análise continua avisando o mecanismo (não devolve o deslocamento enorme da rigidez residual).
    /// </summary>
    [Fact]
    public void Carga_que_depende_da_barra_frouxa_e_mecanismo()
    {
        var model = BracedBay();
        model.RemoveMember(4);
        var load = new LoadCase("V").Add(new NodalLoad(model.GetNode(2), Fx: 1e-3));
        var error = Assert.Throws<MechanismException>(() => { LinearStaticAnalysis.Run(model, load); });
        Assert.Equal("MECANISMO", error.GetDiagnostic().Code);
        Assert.Throws<MechanismException>(() => { PDeltaAnalysis.Run(model, load); });
    }

    /// <summary>
    /// Esticador: barra comum (1–2) e tirante só de tração (2–3) em linha, de mesma rigidez k = EA/L, entre dois
    /// apoios fixos. O tirante recebe um encurtamento imposto δ e o nó 2 uma força F para o lado do tirante. Pelo
    /// equilíbrio do nó, k·u = k·(δ − u) + F: u = (k·δ + F)/(2k) e N do tirante = (k·δ − F)/2. Enquanto F &lt; k·δ o
    /// tirante segue tracionado, embora os nós se aproximem (u &gt; 0); antes ele era desligado. Com F &gt; k·δ
    /// afrouxa e u = F/k. Vale igual para o encurtamento por temperatura.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Tirante_com_esticador_fica_tracionado_ate_a_carga_vencer_a_protensao(bool byTemperature)
    {
        const double l = 2, delta = 0.002;
        var steel = new Material("aço", E) { ThermalExpansion = 1.2e-5 };
        var model = StructuralModel.Plane();
        var n = new[] { model.AddPlaneNode(1, 0, 0), model.AddPlaneNode(2, l, 0), model.AddPlaneNode(3, 2 * l, 0) };
        model.AddMember(new Member(1, n[0], n[1], PlaneSection, steel, MemberBehavior.Truss));
        var tie = model.AddMember(new Member(2, n[1], n[2], PlaneSection, steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        model.AddSupport(Support.Pinned(n[0]));
        model.AddSupport(Support.Pinned(n[2]));
        model.AddSupport(new Support(n[1], new[] { false, true, true, true, true, true }));
        var k = EA / l;

        LoadCase Case(double f)
        {
            var lc = new LoadCase("esticador").Add(new NodalLoad(n[1], Fx: f));
            return byTemperature
                ? lc.Add(new MemberTemperatureLoad(tie, -delta / (1.2e-5 * l)))
                : lc.Add(new MemberElongation(tie, -delta));
        }

        var taut = LinearStaticAnalysis.Run(model, Case(0.4 * k * delta));
        Near(0.7 * delta, taut.Displacement(2).Ux);
        Near(0.3 * k * delta, taut.InternalForcesAt(2, 1).N);
        Near(0.7 * k * delta, taut.InternalForcesAt(1, 1).N);

        var slack = LinearStaticAnalysis.Run(model, Case(1.5 * k * delta));
        Near(1.5 * delta, slack.Displacement(2).Ux);
        Assert.Equal(0, slack.InternalForcesAt(2, 1).N);
    }
}
