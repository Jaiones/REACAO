using System.Text.Json;
using Reacao.Core.Model;
using Reacao.OpenSees;
using Reacao.Solver;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Análise modal pela ponte: períodos e formas (MAC) dos dois motores, com massa concentrada e consistente das
/// barras e massas nos nós; os dez pórticos SMF de Elkady e Lignos exportados pelo Reação e resolvidos no OpenSees.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class ModalBridgeTests : BridgeTestBase
{
    private static readonly Material Steel = new("aço", 2.0e8, 78.5, 7.7e7, 1.2e-5, 7.85);
    private static readonly Section Profile = new("perfil", 0.008, 1.2e-4, 4.0e-5, 6.0e-7);

    public ModalBridgeTests(ITestOutputHelper output)
        : base(output)
    {
    }

    private static StructuralModel PlaneFrame(out Node[] floor)
    {
        var model = StructuralModel.Plane();
        var section = Section.Plane("perfil", 0.008, 1.2e-4);
        var id = 0;
        var member = 0;
        var previous = new[] { model.AddPlaneNode(++id, 0, 0), model.AddPlaneNode(++id, 6, 0) };
        foreach (var n in previous)
        {
            model.AddSupport(Support.Fixed(n));
        }

        var floors = new List<Node>();
        for (var level = 1; level <= 3; level++)
        {
            var current = new[] { model.AddPlaneNode(++id, 0, 3.2 * level), model.AddPlaneNode(++id, 6, 3.2 * level) };
            model.AddMember(new Member(++member, previous[0], current[0], section, Steel));
            model.AddMember(new Member(++member, previous[1], current[1], section, Steel));
            model.AddMember(new Member(++member, current[0], current[1], section, Steel));
            floors.AddRange(current);
            previous = current;
        }

        floor = floors.ToArray();
        return model;
    }

    /// <summary>Massa concentrada das barras (ρ·A·L/2 em cada nó) mais massas nos nós com valores por direção e inércia de rotação.</summary>
    [Fact]
    public async Task Portico_plano_com_massa_concentrada()
    {
        var model = PlaneFrame(out var floor);
        var masses = floor.Select((n, i) => new NodalMass(n, 4.0 + i) { Z = 1.5, InertiaY = 0.2 }).ToArray();
        var options = new ModalOptions { Mass = MassFormulation.Lumped, NodalMasses = masses };
        var report = await AssertAgreesAsync(model, new EngineAnalysis[] { new ModalRequest(4, options) }, tolerance: 1e-8);
        Assert.Contains(report.Summaries, s => s.Quantity == ComparedQuantity.Period && s.Count == 4);
        Assert.Contains(report.Summaries, s => s.Quantity == ComparedQuantity.ModeShape);
        Assert.Contains(FormulationCatalog.Mass, report.Explanations);
    }

    /// <summary>
    /// Massa consistente das barras num pórtico plano: mesma matriz nos dois motores nas parcelas axial e de flexão
    /// (Cook, Malkus e Plesha, 3ª ed., seção 13.3).
    /// </summary>
    [Fact]
    public async Task Portico_plano_com_massa_consistente()
    {
        var model = PlaneFrame(out _);
        await AssertAgreesAsync(model, new EngineAnalysis[] { new ModalRequest(5, new ModalOptions { Mass = MassFormulation.Consistent }) }, tolerance: 1e-8);
    }

    /// <summary>
    /// Massa das barras num pórtico espacial com barras inclinadas e giro de seção: concentrada (perfil aberto) e
    /// consistente (tubo circular, em que a constante de torção J é o momento polar de inércia). Nos dois casos os
    /// motores têm a mesma matriz de massa.
    /// </summary>
    [Theory]
    [InlineData(MassFormulation.Lumped)]
    [InlineData(MassFormulation.Consistent)]
    public async Task Portico_espacial_com_massa_das_barras(MassFormulation mass)
    {
        var section = mass == MassFormulation.Lumped ? Profile : new Section("tubo", 0.008, 1.0e-4, 1.0e-4, 2.0e-4);
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 0.4, 0.2, 3.4);
        var n3 = model.AddNode(3, 5, 1, 4.0);
        var n4 = model.AddNode(4, 5, 1, 0);
        var n5 = model.AddNode(5, 5, 4.5, 4.0);
        model.AddMember(new Member(1, n1, n2, section, Steel) { RollAngle = 0.5 });
        model.AddMember(new Member(2, n2, n3, section, Steel) { RollAngle = -0.2 });
        model.AddMember(new Member(3, n4, n3, section, Steel));
        model.AddMember(new Member(4, n3, n5, section, Steel));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n4));
        await AssertAgreesAsync(model, new EngineAnalysis[] { new ModalRequest(6, new ModalOptions { Mass = mass }) }, tolerance: 1e-8);
    }

    /// <summary>
    /// Nó do espaço em que só chega uma barra rotulada (apoio articulado na ponta rotulada): as duas rotações de flexão
    /// não têm rigidez, e o script as trava como o Reação. Antes o OpenSees dava modos espúrios (1 − MAC de 0,3 a 0,4).
    /// </summary>
    [Fact]
    public async Task Rotacoes_sem_rigidez_no_espaco_travadas()
    {
        var (model, load) = MemberLoadsBridgeTests.Frame();
        var report = await AssertAgreesAsync(model, new EngineAnalysis[] { new StaticAnalysis(load), new ModalRequest(4, new ModalOptions { Mass = MassFormulation.Lumped }) }, tolerance: 1e-8);
        Assert.Contains(report.Diagnostics, d => d.Code == BridgeDiagnostics.RotationsLocked);
    }

    /// <summary>
    /// Inércia de torção na massa consistente. Balanço de 4 m de perfil aberto (Iy + Iz = 1,6·10⁻⁴ m⁴, J = 6·10⁻⁷ m⁴).
    /// O Reação usa o momento polar de inércia, ρ·(Iy + Iz), e o 1º modo é o de torção: ω = (π/2L)·√(G·J/(ρ·(Iy + Iz)))
    /// = 75,3 rad/s (barra com torção de Saint-Venant; solução fechada da barra engastada e livre). O OpenSees 3.8 usa a
    /// constante de torção J no lugar do momento polar; a ponte põe a diferença num elemento auxiliar em paralelo (rigidez
    /// e massa de translação 10⁻¹² das da barra), e os modos coincidem, os de torção e os de flexão (78,4 e 135,9 rad/s;
    /// exatos 78,43 e 135,85).
    /// </summary>
    [Fact]
    public async Task Massa_consistente_e_a_inercia_de_torcao_do_perfil_aberto()
    {
        var model = new StructuralModel();
        var nodes = Enumerable.Range(0, 5).Select(i => model.AddNode(i + 1, i, 0, 0)).ToArray();
        for (var i = 0; i < 4; i++)
        {
            model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], Profile, Steel));
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        var (report, reacao, opensees) = await CompareAsync(model, new EngineAnalysis[] { new ModalRequest(3, new ModalOptions { Mass = MassFormulation.Consistent }) }, tolerance: 1e-8);
        var torsion = Math.PI / (2 * 4.0) * Math.Sqrt(Steel.ShearModulus * Profile.TorsionConstant / (Steel.MassDensity * (Profile.InertiaY + Profile.InertiaZ)));
        double Omega(EngineResults r, int mode) => 2 * Math.PI / r.Modals[0].Modes[mode].Period;
        Output.WriteLine($"torção exata {torsion:F3}; Reação {Omega(reacao, 0):F3}, {Omega(reacao, 1):F3}, {Omega(reacao, 2):F3}; OpenSees {Omega(opensees.Results, 0):F3}, {Omega(opensees.Results, 1):F3}, {Omega(opensees.Results, 2):F3}");
        Assert.InRange(Omega(reacao, 0) / torsion, 1.0, 1.01);
        Assert.InRange(Omega(opensees.Results, 1), 78.43, 78.44);
        Assert.Contains("inércia de torção da massa da barra 1", opensees.Export.Script);
        Assert.True(report.Agrees, string.Join(" | ", report.LargestDeviations.Take(3).Select(i => $"{i.Location} {i.Reference:G9} × {i.Other:G9}")));
    }

    /// <summary>
    /// Massa consistente com trecho rígido: o trecho vai por nó e rigidLink (a massa consistente do OpenSees não acompanha
    /// o -jntOffset), e os modos coincidem com os do Reação, assim como a estática do mesmo modelo.
    /// </summary>
    [Fact]
    public async Task Massa_consistente_com_trecho_rigido()
    {
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 0, 0, 3.5);
        var n3 = model.AddNode(3, 5, 0.5, 3.5);
        var n4 = model.AddNode(4, 5, 0.5, 0);
        model.AddMember(new Member(1, n1, n2, Profile, Steel) { OffsetAtEnd = new Vector3(0, 0, -0.3) });
        var beam = model.AddMember(new Member(2, n2, n3, Profile, Steel)
        {
            RollAngle = 0.2,
            OffsetAtStart = new Vector3(0.25, 0.02, 0),
            OffsetAtEnd = new Vector3(-0.2, 0, -0.05),
        });
        model.AddMember(new Member(3, n4, n3, Profile, Steel) { OffsetAtEnd = new Vector3(0, 0, -0.25) });
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n4));
        var load = model.AddLoadCase(new LoadCase("q", includeSelfWeight: true).Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -10)).Add(new NodalLoad(n2, Fx: 12, Fy: -4)));
        var report = await AssertAgreesAsync(model, new EngineAnalysis[]
        {
            new StaticAnalysis(load),
            new ModalRequest(5, new ModalOptions { Mass = MassFormulation.Consistent, NodalMasses = new[] { new NodalMass(n2, 0.8), new NodalMass(n3, 0.8) } }),
        }, tolerance: 1e-8);
        Assert.False(report.IsEmpty);
    }

    /// <summary>Treliça plana com massa concentrada das barras e uma massa no nó.</summary>
    [Fact]
    public async Task Trelica_com_massa_concentrada()
    {
        var model = StructuralModel.Plane();
        var bar = Section.Plane("barra", 0.0015, 1e-7);
        var bottom = Enumerable.Range(0, 4).Select(i => model.AddPlaneNode(i + 1, 3.0 * i, 0)).ToArray();
        var top = Enumerable.Range(0, 3).Select(i => model.AddPlaneNode(i + 11, 1.5 + 3.0 * i, 2.0)).ToArray();
        var id = 0;
        for (var i = 0; i < 3; i++)
        {
            model.AddMember(new Member(++id, bottom[i], bottom[i + 1], bar, Steel, MemberBehavior.Truss));
            model.AddMember(new Member(++id, bottom[i], top[i], bar, Steel, MemberBehavior.Truss));
            model.AddMember(new Member(++id, top[i], bottom[i + 1], bar, Steel, MemberBehavior.Truss));
        }

        model.AddMember(new Member(++id, top[0], top[1], bar, Steel, MemberBehavior.Truss));
        model.AddMember(new Member(++id, top[1], top[2], bar, Steel, MemberBehavior.Truss));
        model.AddSupport(Support.Pinned(bottom[0]));
        model.AddSupport(Support.RollerZ(bottom[3]));
        var options = new ModalOptions { Mass = MassFormulation.Lumped, NodalMasses = new[] { new NodalMass(top[1], 2.0) } };
        await AssertAgreesAsync(model, new EngineAnalysis[] { new ModalRequest(3, options) }, tolerance: 1e-8);
    }

    /// <summary>
    /// Pórtico espacial com diafragma rígido e massa só nos nós (massa do material desligada): o caso típico de
    /// prédio. Planta retangular, para os modos de translação não terem períodos repetidos.
    /// </summary>
    [Fact]
    public async Task Portico_espacial_com_diafragma_e_massa_nos_nos()
    {
        var model = new StructuralModel();
        var xy = new[] { (0.0, 0.0), (7.0, 0.0), (7.0, 4.0), (0.0, 4.0) };
        var bases = xy.Select((p, i) => model.AddNode(i + 1, p.Item1, p.Item2, 0)).ToArray();
        var tops = xy.Select((p, i) => model.AddNode(i + 11, p.Item1, p.Item2, 3)).ToArray();
        var id = 0;
        for (var i = 0; i < 4; i++)
        {
            model.AddMember(new Member(++id, bases[i], tops[i], Profile, Steel));
            model.AddMember(new Member(++id, tops[i], tops[(i + 1) % 4], Profile, Steel));
            model.AddSupport(Support.Fixed(bases[i]));
        }

        model.AddDiaphragm("piso", tops);
        var options = new ModalOptions { MaterialMass = false, NodalMasses = tops.Select((n, i) => new NodalMass(n, 5.0 + 2 * i)).ToArray() };
        await AssertAgreesAsync(model, new EngineAnalysis[] { new ModalRequest(3, options) }, tolerance: 1e-8);
    }

    /// <summary>Monta o pórtico SMF convertido (mesma leitura de <c>OpenSeesSmfTests.Load</c>, nos testes do motor).</summary>
    /// <param name="rigidAbove">Molas de ponta mais rígidas que este valor viram ligação rígida.</param>
    private static (StructuralModel Model, ModalOptions Masses, double[] OpenSeesEigenvalues) LoadSmf(string name, double rigidAbove = double.PositiveInfinity)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "OpenSeesSMF", name + ".json");
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        var root = json.RootElement;
        var model = StructuralModel.Plane();
        var nodes = new Dictionary<int, Node>();
        foreach (var n in root.GetProperty("nodes").EnumerateObject())
        {
            var id = int.Parse(n.Name);
            var xy = n.Value.EnumerateArray().Select(v => v.GetDouble()).ToArray();
            nodes[id] = model.AddPlaneNode(id, xy[0], xy[1]);
        }

        var memberId = 0;
        foreach (var m in root.GetProperty("members").EnumerateArray())
        {
            var i = nodes[m.GetProperty("i").GetInt32()];
            var j = nodes[m.GetProperty("j").GetInt32()];
            var truss = m.GetProperty("truss").GetBoolean();
            var inertia = truss ? 1.0 : m.GetProperty("I").GetDouble();
            EndConnection Connection(int side)
            {
                var c = m.GetProperty("conn")[side];
                return c.ValueKind == JsonValueKind.Null || c.GetDouble() > rigidAbove ? EndConnection.Rigid : new EndConnection(My: c.GetDouble());
            }

            var offset = m.GetProperty("offset").GetDouble();
            var offsetEnd = m.TryGetProperty("offsetEnd", out var b) ? b.GetDouble() : 0.0;
            var axis = new Vector3(j.X - i.X, 0, j.Z - i.Z).Normalized();
            model.AddMember(new Member(++memberId, i, j, Section.Plane($"barra {memberId}", m.GetProperty("A").GetDouble(), inertia), new Material("aço", m.GetProperty("E").GetDouble()), truss ? MemberBehavior.Truss : MemberBehavior.Frame)
            {
                ConnectionAtStart = truss ? EndConnection.Rigid : Connection(0),
                ConnectionAtEnd = truss ? EndConnection.Rigid : Connection(1),
                OffsetAtStart = axis * offset,
                OffsetAtEnd = axis * -offsetEnd,
            });
        }

        foreach (var f in root.GetProperty("fix").EnumerateObject())
        {
            var v = f.Value.EnumerateArray().Select(x => x.GetInt32() == 1).ToArray();
            model.AddSupport(new Support(nodes[int.Parse(f.Name)], new[] { v[0], false, v[1], false, v[2], false }));
        }

        var tie = 0;
        foreach (var t in root.GetProperty("uxTies").EnumerateArray())
        {
            model.AddEqualConstraint($"piso {++tie}", new[] { true, false, false, false, false, false }, nodes[t[0].GetInt32()], nodes[t[1].GetInt32()]);
        }

        var masses = root.GetProperty("mass").EnumerateObject().Select(p =>
        {
            var v = p.Value.EnumerateArray().Select(x => x.GetDouble()).ToArray();
            return new NodalMass(nodes[int.Parse(p.Name)], v[0]) { X = v[0], Y = 0, Z = v[1], InertiaY = v[2] };
        }).ToArray();
        var eigen = root.GetProperty("eigenvalues").EnumerateArray().Select(x => x.GetDouble()).ToArray();
        return (model, new ModalOptions { NodalMasses = masses }, eigen);
    }

    /// <summary>
    /// Os dez pórticos especiais de aço (SMF) de A. Elkady e D. G. Lignos (https://github.com/amaelkady/OpenSEES_Models_SMF,
    /// GPL-3.0; Earthquake Eng. Struct. Dyn. 43(13), 2014, e 44(8), 2015), na forma convertida para barras do Reação
    /// (Data/OpenSeesSMF, os mesmos dados de <c>OpenSeesSmfTests</c>): a ponte exporta o modelo convertido, com rótulas,
    /// ligações semirrígidas, trechos rígidos, treliças, igualdades de Ux e massas por andar, e o OpenSees o resolve.
    /// <para>
    /// Duas conferências: (1) Reação × OpenSees pela ponte, mesmo modelo: formas com 1 − MAC abaixo de 10⁻⁹ e períodos
    /// iguais em 10⁻⁵ (coincidem em 10⁻⁷ desde a correção da condensação com molas muito rígidas, issue #47 — ver
    /// <see cref="SMF_molas_muito_rigidas_na_condensacao"/>); (2) OpenSees pela ponte × OpenSees com o modelo .tcl
    /// original (autovalores registrados): 0,02% nos quatro primeiros modos e 0,05% nos demais, a mesma tolerância do
    /// teste do motor — a diferença vem das molas de penalidade de 10⁹ do original (catálogo: "restricoes").
    /// </para>
    /// </summary>
    [Theory]
    [InlineData("SMF2B")]
    [InlineData("SMF4B")]
    [InlineData("SMF8B")]
    [InlineData("SMF12B")]
    [InlineData("SMF20B")]
    [InlineData("SMF2CG")]
    [InlineData("SMF4CG")]
    [InlineData("SMF8CG")]
    [InlineData("SMF12CG")]
    [InlineData("SMF20CG")]
    public async Task Porticos_SMF_pela_ponte(string name)
    {
        var (model, masses, recorded) = LoadSmf(name);
        var options = new ComparisonOptions
        {
            RelativeTolerance = 1e-9,
            Tolerances = new Dictionary<ComparedQuantity, double> { [ComparedQuantity.Period] = 1e-5 },
        };
        var (report, _, opensees) = await CompareAsync(model, new EngineAnalysis[] { new ModalRequest(recorded.Length, masses) }, options: options);
        Assert.True(opensees.Export.Supported, string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        Assert.True(report.Agrees, string.Join(" | ", report.Diagnostics.Select(d => d.Message)));
        Assert.DoesNotContain(report.Diagnostics, d => d.Code is BridgeDiagnostics.AnalysisFailed or BridgeDiagnostics.NotCompared);
        Assert.Contains(FormulationCatalog.SemiRigid, report.Explanations);
        Assert.Contains(FormulationCatalog.Constraints, report.Explanations);
        var modes = Assert.Single(opensees.Results.Modals).Modes;
        Assert.Equal(recorded.Length, modes.Count);
        for (var k = 0; k < recorded.Length; k++)
        {
            var original = 2 * Math.PI / Math.Sqrt(recorded[k]);
            Assert.InRange(modes[k].Period / original - 1, -(k < 4 ? 2e-4 : 5e-4), k < 4 ? 2e-4 : 5e-4);
        }

        Output.WriteLine($"{name}: T1 pela ponte {modes[0].Period:F7} s; original {2 * Math.PI / Math.Sqrt(recorded[0]):F7} s");
    }

    /// <summary>
    /// O que a comparação achou no Reação (issue #47, corrigido no PR #51): os modelos SMF convertidos têm molas de
    /// ponta de até 2·10¹⁸ (kip·pol/rad), dez ordens de grandeza acima de E·I/L das barras. A condensação da rigidez
    /// subtraía números quase iguais e o 1º período saía 4·10⁻⁶ diferente do OpenSees, que soma a flexibilidade da
    /// mola (1/k, desprezível). Agora o motor trata como rígida a ligação acima de 10⁸ vezes a rigidez da barra: com
    /// as molas como estão, os dois motores coincidem em 10⁻⁷ no 1º período, e trocar as molas por ligação rígida não
    /// muda nenhum dos dois.
    /// </summary>
    [Fact]
    public async Task SMF_molas_muito_rigidas_na_condensacao()
    {
        var options = new ComparisonOptions { RelativeTolerance = 1e-7 };
        var (asIs, masses, recorded) = LoadSmf("SMF2CG");
        var (withSprings, _, _) = await CompareAsync(asIs, new EngineAnalysis[] { new ModalRequest(recorded.Length, masses) }, options: options);
        var first = withSprings.Items.Single(i => i.Quantity == ComparedQuantity.Period && i.Component == "modo 1");
        Assert.True(withSprings.Agrees);
        Assert.InRange(first.RelativeDifference, 0, 1e-7);

        var (rigid, rigidMasses, _) = LoadSmf("SMF2CG", rigidAbove: 1e15);
        var (withoutSprings, _, _) = await CompareAsync(rigid, new EngineAnalysis[] { new ModalRequest(recorded.Length, rigidMasses) }, options: options);
        Assert.True(withoutSprings.Agrees);
        var openSeesChange = withoutSprings.Items.Single(i => i.Quantity == ComparedQuantity.Period && i.Component == "modo 1").Other / first.Other - 1;
        var reacaoChange = withoutSprings.Items.First(i => i.Quantity == ComparedQuantity.Period).Reference / first.Reference - 1;
        Output.WriteLine($"Reação mudou {reacaoChange:E1}; OpenSees mudou {openSeesChange:E1}");
        Assert.InRange(Math.Abs(openSeesChange), 0, 1e-7);
        Assert.InRange(Math.Abs(reacaoChange), 0, 1e-7);
    }
}
