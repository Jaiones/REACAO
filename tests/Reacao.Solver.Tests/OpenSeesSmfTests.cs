using System.Text.Json;
using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;

namespace Reacao.Solver.Tests;

/// <summary>
/// Pórticos especiais de aço (SMF) do repositório OpenSEES_Models_SMF de A. Elkady e D. G. Lignos (EPFL e
/// Southampton, 2019; licença GPL-3.0; https://github.com/amaelkady/OpenSEES_Models_SMF): prédios arquétipo de Los
/// Angeles com 2 a 20 andares, modelados com plasticidade concentrada (molas IMK nas vigas com seção reduzida e nos
/// pilares, elementos com rigidez modificada pelo fator n = 10), zona do painel de Krawinkler (paralelogramo rígido
/// com mola de rotação), coluna inclinada de gravidade presa por treliças rígidas e massas sísmicas por andar.
/// Referências: Elkady e Lignos, Earthquake Eng. Struct. Dyn. 43(13), 2014, e 44(8), 2015.
/// <para>
/// Os modelos .tcl originais foram rodados no OpenSees (OpenSeesPy 3.8) e registrados comando a comando; o mesmo
/// modelo foi convertido para barras planas do Reação (Data/OpenSeesSMF), com a mesma rigidez elemento a elemento: nós
/// ligados nas translações viram um nó só, cada mola de comprimento nulo entra em série na ponta da barra, e a
/// rigidez básica de cada elemento (inclusive os de rigidez modificada) é reproduzida por uma barra EI' com molas nas
/// pontas ou, nas emendas de pilar, com trecho rígido. Os autovalores do OpenSees vêm do mesmo registro.
/// </para>
/// </summary>
public class OpenSeesSmfTests
{
    private readonly ITestOutputHelper _out;

    public OpenSeesSmfTests(ITestOutputHelper output) => _out = output;

    internal sealed record Frame(StructuralModel Model, ModalOptions Masses, double[] OpenSeesEigenvalues, Dictionary<int, Node> Nodes);

    /// <summary>Monta o pórtico convertido (unidades do original: kip, polegada, segundo).</summary>
    internal static Frame Load(string name)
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
            var e = m.GetProperty("E").GetDouble();
            var area = m.GetProperty("A").GetDouble();
            var truss = m.GetProperty("truss").GetBoolean();
            var inertia = truss ? 1.0 : m.GetProperty("I").GetDouble();
            EndConnection Connection(int side)
            {
                var c = m.GetProperty("conn")[side];
                return c.ValueKind == JsonValueKind.Null ? EndConnection.Rigid : new EndConnection(My: c.GetDouble());
            }

            var offset = m.GetProperty("offset").GetDouble();
            var offsetEnd = m.TryGetProperty("offsetEnd", out var b) ? b.GetDouble() : 0.0;
            var axis = new Vector3(j.X - i.X, 0, j.Z - i.Z).Normalized();
            model.AddMember(new Member(++memberId, i, j, Section.Plane($"barra {memberId}", area, inertia), new Material("aço", e), truss ? MemberBehavior.Truss : MemberBehavior.Frame)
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
            var a = nodes[t[0].GetInt32()];
            var b = nodes[t[1].GetInt32()];
            model.AddEqualConstraint($"piso {++tie}", new[] { true, false, false, false, false, false }, a, b);
        }

        var masses = root.GetProperty("mass").EnumerateObject().Select(p =>
        {
            var v = p.Value.EnumerateArray().Select(x => x.GetDouble()).ToArray();
            return new NodalMass(nodes[int.Parse(p.Name)], v[0]) { X = v[0], Y = 0, Z = v[1], InertiaY = v[2] };
        }).ToArray();
        var eigen = root.GetProperty("eigenvalues").EnumerateArray().Select(x => x.GetDouble()).ToArray();
        return new Frame(model, new ModalOptions { NodalMasses = masses }, eigen, nodes);
    }

    private static string Percent(double x) => (x >= 0 ? "+" : "") + (x * 100).ToString("F4") + "%";

    /// <summary>
    /// Períodos de todos os modos que o arquivo .tcl calcula (um por andar), nos dez pórticos: 2, 4, 8, 12 e 20
    /// andares, sem laje composta (B) e com a laje composta na rigidez das vigas e das ligações de gravidade (CG).
    /// Primeiro modo no OpenSees: SMF2B 0,9004; SMF4B 1,4320; SMF8B 1,9135; SMF12B 2,5713; SMF20B 3,2920; SMF2CG
    /// 0,8338; SMF4CG 1,3096; SMF8CG 1,8027; SMF12CG 2,4401; SMF20CG 3,1869 s.
    /// <para>
    /// Tolerância: 0,02% nos quatro primeiros modos e 0,05% nos demais. A diferença que sobra vem da conversão, não do
    /// motor: o original liga nós por molas elásticas de 1e9 (penalidade), que o modelo convertido trata como ligação
    /// rígida; com essas molas a 1e11 o próprio OpenSees cai nos períodos do Reação (SMF20B, modo 13: 0,08083 →
    /// 0,08081 s), e o modelo convertido remontado no OpenSees dá os períodos do Reação até a quinta casa.
    /// </para>
    /// </summary>
    [Theory]
    [InlineData("SMF2B")]
    [InlineData("SMF4B")]
    [InlineData("SMF8B")]
    [InlineData("SMF12B")]
    [InlineData("SMF2CG")]
    [InlineData("SMF4CG")]
    [InlineData("SMF8CG")]
    [InlineData("SMF12CG")]
    public void Periodos_iguais_aos_do_OpenSees(string name) => ComparePeriods(name);

    /// <summary>Os dois pórticos de 20 andares (1034 barras), à parte por levarem uns 2,5 min cada.</summary>
    [Theory]
    [Trait("Duracao", "Longa")]
    [InlineData("SMF20B")]
    [InlineData("SMF20CG")]
    public void Periodos_iguais_aos_do_OpenSees_20_andares(string name) => ComparePeriods(name);

    private void ComparePeriods(string name)
    {
        var frame = Load(name);
        var modes = ModalAnalysis.Run(frame.Model, frame.OpenSeesEigenvalues.Length, frame.Masses).Modes;
        for (var k = 0; k < frame.OpenSeesEigenvalues.Length; k++)
        {
            var reference = 2 * Math.PI / Math.Sqrt(frame.OpenSeesEigenvalues[k]);
            _out.WriteLine($"{name} modo {k + 1}: Reação {modes[k].Period:F5} s, OpenSees {reference:F5} s ({Percent(modes[k].Period / reference - 1)})");
        }

        for (var k = 0; k < frame.OpenSeesEigenvalues.Length; k++)
        {
            TestModels.Near(2 * Math.PI / Math.Sqrt(frame.OpenSeesEigenvalues[k]), modes[k].Period, relative: k < 4 ? 2e-4 : 5e-4);
        }
    }
}
