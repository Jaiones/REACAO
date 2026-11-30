using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Exemplos resolvidos de livros. Cada teste cita a fonte; os valores do livro são arredondados,
/// por isso a tolerância é a do arredondamento publicado. Os exemplos do Logan estão em unidades americanas
/// ou em N e m: o núcleo não converte unidades, basta o sistema ser consistente.
/// </summary>
public class BenchmarkTests
{
    /// <summary>
    /// Hibbeler, Análise das Estruturas, 8ª ed., Exemplo 14.3 (p. 414–415): treliça de dois membros,
    /// carga de 2 kN para baixo no nó 2. Respostas do livro: D1 = 4,505/AE, D2 = −19,003/AE,
    /// q1 = −1,5 kN, q2 = 2,5 kN, reações Q3 = −1,5, Q4 = 0, Q5 = 1,5 e Q6 = 2,0 kN.
    /// </summary>
    [Fact]
    public void Hibbeler_exemplo_14_3_trelica_de_dois_membros()
    {
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 3, 4);
        var n2 = model.AddPlaneNode(2, 0, 0);
        var n3 = model.AddPlaneNode(3, 3, 0);
        model.AddMember(Truss(1, n2, n3));
        model.AddMember(Truss(2, n2, n1));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.Pinned(n3));
        var lc = model.AddLoadCase(new LoadCase("Exemplo 14.3").Add(new NodalLoad(n2, Fz: -2)));

        var r = LinearStaticAnalysis.Run(model, lc);

        // O livro usa coeficientes da matriz arredondados para 3 casas (0,405; 0,096…): os deslocamentos exatos
        // são 4,5/AE e −19,0/AE. Tolerância de 0,2% cobre o arredondamento publicado.
        Near(4.505 / EA, r.Displacement(2).Ux, relative: 2e-3);
        Near(-19.003 / EA, r.Displacement(2).Uz, relative: 2e-3);
        Near(-1.5, r.InternalForcesAt(1, 1.5).N, relative: 1e-9);
        Near(2.5, r.InternalForcesAt(2, 2.5).N, relative: 1e-9);
        Near(-1.5, r.Reaction(3).Fx);
        Near(0, r.Reaction(3).Fz, absolute: 1e-9);
        Near(1.5, r.Reaction(1).Fx);
        Near(2.0, r.Reaction(1).Fz);
        Assert.True(r.Equilibrium.IsSatisfied());
        Assert.Contains(r.Notes, n => n.Contains("travadas automaticamente"));
    }

    /// <summary>
    /// Logan, A First Course in the Finite Element Method, 4ª ed., Exemplo 5.7 (p. 259–260):
    /// cossenos diretores dos eixos locais da barra de (0, 0, 0) a (3, 4, 12), eq. 5.5.22.
    /// </summary>
    [Fact]
    public void Logan_exemplo_5_7_eixos_locais_da_barra_no_espaco()
    {
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 3, 4, 12);
        var m = new Member(1, a, b, SpaceSection, Steel3D);

        var axes = m.LocalAxes();

        Near(13, m.Length);
        double[,] expected =
        {
            { 3.0 / 13, 4.0 / 13, 12.0 / 13 },
            { -4.0 / 5, 3.0 / 5, 0 },
            { -36.0 / 65, -48.0 / 65, 5.0 / 13 },
        };
        for (var i = 0; i < 3; i++)
        {
            for (var j = 0; j < 3; j++)
            {
                Near(expected[i, j], axes[i, j], absolute: 1e-14);
            }
        }
    }

    /// <summary>
    /// Logan, 4ª ed., Exemplo 5.8 (p. 261–268): pórtico espacial de três barras de 100 in que chegam ao nó 1
    /// pelos eixos X, Z e Y, engastadas na outra ponta. E = 30 000 ksi, G = 10 000 ksi, J = 50 in⁴,
    /// Iy = Iz = 100 in⁴, A = 10 in². Cargas no nó 1: Fy = −50 kip e Mx = −1000 kip·in.
    /// Respostas: deslocamentos da eq. 5.5.40 e esforços locais das eqs. 5.5.41 a 5.5.43.
    /// </summary>
    [Fact]
    public void Logan_exemplo_5_8_portico_espacial_de_tres_barras()
    {
        var mat = new Material("Logan 5.8", 30000, 0, 10000);
        var sec = new Section("Logan 5.8", 10, 100, 100, 50);
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, -100, 0, 0);
        var n3 = model.AddNode(3, 0, 0, -100);
        var n4 = model.AddNode(4, 0, -100, 0);
        model.AddMember(new Member(1, n2, n1, sec, mat));
        model.AddMember(new Member(2, n3, n1, sec, mat));
        model.AddMember(new Member(3, n4, n1, sec, mat));
        model.AddSupport(Support.Fixed(n2));
        model.AddSupport(Support.Fixed(n3));
        model.AddSupport(Support.Fixed(n4));
        var lc = model.AddLoadCase(new LoadCase("Exemplo 5.8").Add(new NodalLoad(n1, Fy: -50, Mx: -1000)));

        var r = LinearStaticAnalysis.Run(model, lc);

        // Eq. 5.5.40 (o livro publica 3 a 4 algarismos significativos; o deslocamento em y vem como 0,014).
        var d = r.Displacement(1);
        Near(7.098e-5, d.Ux, relative: 1e-3);
        Near(-0.014, d.Uy, relative: 1e-3);
        Near(-2.352e-3, d.Uz, relative: 1e-3);
        Near(-3.996e-3, d.Rx, relative: 1e-3);
        Near(1.78e-5, d.Ry, relative: 1e-3);
        Near(-1.033e-4, d.Rz, relative: 1e-3);

        // Eqs. 5.5.41 a 5.5.43: [Fx, Fy, Fz, Mx, My, Mz] na extremidade inicial e na final de cada barra.
        // A eq. 5.5.44 confirma que o cortante da barra 1, o cortante da barra 2 e a normal da barra 3
        // (0,318 + 7,697 + 41,985) equilibram os 50 kip aplicados.
        AssertEndForces(r.MemberEnd(1),
            -0.213, 0.318, 0.053, 19.98, -3.165, 18.991,
            0.213, -0.318, -0.053, -19.98, -2.097, 12.79);
        AssertEndForces(r.MemberEnd(2),
            7.056, 7.697, -0.029, 0.517, 0.94, 264.957,
            -7.056, -7.697, 0.029, -0.517, 2.008, 504.722);
        AssertEndForces(r.MemberEnd(3),
            41.985, -0.183, -7.108, -0.089, 235.532, -6.073,
            -41.985, 0.183, 7.108, 0.089, 475.297, -12.273);

        Near(50, r.MemberEnd(1).FyI + r.MemberEnd(2).FyI + r.MemberEnd(3).FxI, relative: 1e-9);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// Logan, 4ª ed., Exemplo 3.8 (p. 93–97): treliça espacial de três barras, E = 1,2 × 10⁶ psi, carga de 1000 lb
    /// em −z no nó 1, que só não se desloca em y. Respostas: d1x = −0,072 in, d1z = −0,264 in (eq. 3.7.20);
    /// tensões σ1 = −945 psi, σ2 = 1440 psi e σ3 = −2850 psi.
    /// O livro resolve à mão com cossenos e rigidezes arredondados a 2 ou 3 algarismos; a tolerância de 1,5% cobre isso.
    /// </summary>
    [Fact]
    public void Logan_exemplo_3_8_trelica_espacial()
    {
        var mat = new Material("Logan 3.8", 1.2e6);
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 72, 0, 0);
        var n2 = model.AddNode(2, 0, 36, 0);
        var n3 = model.AddNode(3, 0, 36, 72);
        var n4 = model.AddNode(4, 0, 0, -48);
        const double a1 = 0.302, a2 = 0.729, a3 = 0.187;
        Section Bar(double area) => new($"A = {area}", area, 0, 0, 0);
        model.AddMember(new Member(1, n1, n2, Bar(a1), mat, MemberBehavior.Truss));
        model.AddMember(new Member(2, n1, n3, Bar(a2), mat, MemberBehavior.Truss));
        model.AddMember(new Member(3, n1, n4, Bar(a3), mat, MemberBehavior.Truss));
        model.AddSupport(new Support(n1, new[] { false, true, false, false, false, false }));
        model.AddSupport(Support.Pinned(n2));
        model.AddSupport(Support.Pinned(n3));
        model.AddSupport(Support.Pinned(n4));
        var lc = model.AddLoadCase(new LoadCase("Exemplo 3.8").Add(new NodalLoad(n1, Fz: -1000)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-0.072, r.Displacement(1).Ux, relative: 1.5e-2);
        Near(-0.264, r.Displacement(1).Uz, relative: 1.5e-2);
        Near(-945, r.InternalForcesAt(1, 10).N / a1, relative: 1.5e-2);
        Near(1440, r.InternalForcesAt(2, 10).N / a2, relative: 1.5e-2);
        Near(-2850, r.InternalForcesAt(3, 10).N / a3, relative: 1.5e-2);

        // Treliça: só esforço normal.
        var s = r.InternalForcesAt(2, 50);
        Near(0, s.Vy, absolute: 1e-9);
        Near(0, s.Vz, absolute: 1e-9);
        Near(0, s.My, absolute: 1e-9);
        Near(0, s.Mz, absolute: 1e-9);
        Near(0, s.T, absolute: 1e-9);
        Assert.True(r.Equilibrium.IsSatisfied());
        Assert.Contains(r.Notes, n => n.Contains("travadas automaticamente"));
    }

    /// <summary>
    /// Logan, 4ª ed., Exemplo 4.5 (p. 172–173): viga biapoiada de 400 mm com 10 000 N no meio do vão, com
    /// deformação por cortante (viga de Timoshenko). E = 207 GPa, G = 80 GPa, seção 25 mm × 50 mm, ks = 5/6.
    /// Resposta: flecha no meio de −2,597 × 10⁻⁴ m (eq. 4.3.36), pela fórmula P·l³·(4 + φ)/(192·E·I) (eq. 4.3.37).
    /// O livro arredonda I para 0,26 × 10⁻⁶ m⁴; a tolerância de 0,5% cobre isso.
    /// </summary>
    [Fact]
    public void Logan_exemplo_4_5_viga_de_Timoshenko()
    {
        const double e = 207e9, g = 80e9, b = 0.025, h = 0.05, p = 10000, span = 0.4;
        var area = b * h;
        var inertia = b * h * h * h / 12;
        var shearArea = 5.0 / 6 * area;
        var mat = new Material("Logan 4.5", e, 0, g);
        var sec = Section.Plane("25x50", area, inertia, shearArea);
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, span / 2, 0);
        var n3 = model.AddPlaneNode(3, span, 0);
        model.AddMember(new Member(1, n1, n2, sec, mat));
        model.AddMember(new Member(2, n2, n3, sec, mat));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.RollerZ(n3));
        var lc = model.AddLoadCase(new LoadCase("Exemplo 4.5").Add(new NodalLoad(n2, Fz: -p)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-2.597e-4, r.Displacement(2).Uz, relative: 5e-3);

        // Eq. 4.3.37 com I exato; φ refere-se à meia viga (L = 0,2 m), como no livro.
        var half = span / 2;
        var phi = 12 * e * inertia / (shearArea * g * half * half);
        Near(-p * span * span * span * (4 + phi) / (192 * e * inertia), r.Displacement(2).Uz, relative: 1e-9, absolute: 0);
    }

    private static void AssertEndForces(MemberEndForces e, params double[] expected)
    {
        var actual = new[] { e.FxI, e.FyI, e.FzI, e.MxI, e.MyI, e.MzI, e.FxJ, e.FyJ, e.FzJ, e.MxJ, e.MyJ, e.MzJ };
        for (var i = 0; i < 12; i++)
        {
            // Valores do livro com 3 casas decimais (ou 2, nos de 19,98 e 12,79).
            Near(expected[i], actual[i], relative: 1e-3, absolute: 6e-4);
        }
    }
}
