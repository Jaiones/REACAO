using Reacao.Core.Model;
using Reacao.Core.Preprocessing;

namespace Reacao.Solver.Tests;

/// <summary>
/// Laje de 1,28 x 3,81 m e 12 cm sobre vigas e quatro pilares (um pano do "Duplex Apartment" da buildingSMART, CC BY 4.0,
/// com a estrutura proposta pelo IFC): uma viga de borda partida por uma barra de 0,6 mm (dois eixos de parede quase
/// coincidentes) leva a maior diagonal da rigidez a ~10¹⁵, e o pivô do giro em torno da normal da casca (~10²) ficava
/// abaixo de 10⁻¹²·máximo: "mecanismo" falso. O pivô agora também é comparado com a diagonal da própria linha
/// (razão pivô/diagonal, Bathe, Finite Element Procedures, 2ª ed., seção 8.2.6). Referência: a mesma laje com a viga
/// partida só no nó de y = −8 m, sem a barra curta.
/// </summary>
public class ShortMemberSlabTests
{
    [Fact]
    public void Barra_de_fracao_de_milimetro_nao_vira_mecanismo_da_laje()
    {
        var (_, nodePlain) = Slab(stub: false);
        var (_, nodeStub) = Slab(stub: true);

        Assert.Equal(nodePlain, nodeStub, Math.Abs(nodePlain) * 1e-4);
        Assert.True(nodePlain < -1e-5, $"flecha {nodePlain}");
    }

    private static (double Analysis, double Center) Slab(bool stub)
    {
        var c = new Material("C25", 24150e3, 25, 24150e3 / 2.4);
        var beam = new Section("V", 0.06, 0.0008, 0.0001125, 0.000344);
        var column = new Section("P", 0.08, 0.00107, 0.000267, 0.000732);
        var model = new StructuralModel();
        var (x0, x1, y0, y1) = (0.2085, 1.4934, -10.0, -6.188);
        var corners = new[] { (x0, y0), (x1, y0), (x1, y1), (x0, y1) };
        var top = new Node[4];
        for (var i = 0; i < 4; i++)
        {
            var foot = model.AddNode(2 * i + 1, corners[i].Item1, corners[i].Item2, 0);
            top[i] = model.AddNode(2 * i + 2, corners[i].Item1, corners[i].Item2, 3.1);
            model.AddSupport(Support.Fixed(foot));
            model.AddMember(new Member(model.Members.Count + 1, foot, top[i], column, c));
        }

        for (var i = 0; i < 4; i++)
        {
            var (a, b) = (top[i], top[(i + 1) % 4]);
            if (i == 1)
            {
                // A viga de referência também passa por y = −8, para as malhas só diferirem pela faixa de 0,6 mm.
                var n1 = model.AddNode(20, x1, -8.0, 3.1);
                if (!stub)
                {
                    model.AddMember(new Member(model.Members.Count + 1, a, n1, beam, c));
                    model.AddMember(new Member(model.Members.Count + 1, n1, b, beam, c));
                    continue;
                }

                var n2 = model.AddNode(21, x1, -8.0006, 3.1);
                model.AddMember(new Member(model.Members.Count + 1, a, n2, beam, c));
                model.AddMember(new Member(model.Members.Count + 1, n2, n1, beam, c));
                model.AddMember(new Member(model.Members.Count + 1, n1, b, beam, c));
                continue;
            }

            model.AddMember(new Member(model.Members.Count + 1, a, b, beam, c));
        }

        model.SetPlate(new Plate(1, corners.Select(p => new Vector3(p.Item1, p.Item2, 3.1)).ToArray(), 0.12, c, 0.5));
        model.AddLoadCase(new LoadCase("SC").Add(new PlatePressure(1, -2, ShellLoadDirection.GlobalZ)));

        var analysis = AnalysisModel.Build(model);
        var result = LinearStaticAnalysis.Run(analysis.Model, analysis.Model.LoadCases[0]);
        var load = 2 * (x1 - x0) * (y1 - y0);
        Assert.Equal(load, analysis.Model.Supports.Sum(s => result.Reaction(s.Node.Id).Fz), load * 1e-4);
        var center = analysis.Model.Shells.SelectMany(s => s.Nodes).Distinct()
            .MinBy(n => Math.Pow(n.X - (x0 + x1) / 2, 2) + Math.Pow(n.Y - (y0 + y1) / 2, 2))!;
        return (0, result.Displacement(center.Id).Uz);
    }
}
