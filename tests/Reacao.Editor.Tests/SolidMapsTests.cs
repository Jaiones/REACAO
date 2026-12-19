using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Reacao.Editor.Results;
using Reacao.Solver;
using Xunit;

namespace Reacao.Editor.Tests;

// 7.1c parte 2: mapa de cores dos sólidos. Pilar de 0,5 × 0,5 × 4 m em quatro hexaedros, base em apoios de rolo, com
// pressão p no topo: compressão uniaxial, σ = p em todo o pilar (Beer et al., Mecânica dos Materiais, 7. ed., 2015,
// cap. 1 e 2, barra com carga axial; ν = 0, sem dilatação lateral), então von Mises = p em cada elemento.
public sealed class SolidMapsTests
{
    private const double P = 800, Side = 0.5, Height = 4;

    private static (StructuralModel Model, ResultState State) Column()
    {
        var m = new StructuralModel();
        var mesh = SolidMesher.Box(m, new Vector3(0, 0, 0), new Vector3(Side, Side, Height), 1, 1, 4,
            new Material("iso", 30e6, 0, 30e6 / 2));
        foreach (var n in mesh.Plane(2, 0))
            m.AddSupport(new Support(n, [n.X == 0, n.Y == 0, true, false, false, false]));
        var lc = new LoadCase("p");
        lc.Add(new SolidFaceLoad(m.Solids.Last(), 1, new Vector3(0, 0, -P)));
        m.AddLoadCase(lc);
        return (m, new ResultState("p", ResultKind.Case, LinearStaticAnalysis.Run(m, lc)));
    }

    [Fact]
    public void Von_mises_map_paints_only_external_faces_with_the_axial_stress()
    {
        var (model, state) = Column();
        var map = ShellMaps.Build(model, state, ShellMapQuantity.VonMises)!;
        // 4 hexaedros × 6 faces − 3 faces internas × 2 lados = 18 faces externas.
        Assert.Equal(18, map.Faces.Count);
        Assert.All(map.Faces, f => Assert.Equal(P, f.Value, 1e-3 * P));
        Assert.Equal("kPa", ShellMaps.Unit(ShellMapQuantity.VonMises));
    }

    [Fact]
    public void Displacement_map_of_solids_grows_to_the_top()
    {
        var (model, state) = Column();
        var map = ShellMaps.Build(model, state, ShellMapQuantity.Displacement)!;
        Assert.Equal(18, map.Faces.Count);
        var top = map.Faces.Single(f => f.Corners.All(c => Math.Abs(c.Z - Height) < 1e-9));
        Assert.Equal(map.Max, top.Value);
        Assert.Equal(P * Height / 30e6, top.Value, 1e-3 * P * Height / 30e6);
        Assert.Null(ShellMaps.Build(model, state, ShellMapQuantity.Mx));
    }
}
