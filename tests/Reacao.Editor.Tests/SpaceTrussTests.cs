using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Reacao.Solver;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Treliça espacial de duas camadas, quadrado sobre quadrado defasado (fila do coordenador, 26/12).</summary>
public class SpaceTrussTests
{
    internal const string Chord = "Tubo Ø 88,90 x 4,75", Web = "Tubo Ø 60,30 x 3,00";

    private static Section Find(string n) => ProfileCatalogs.FindAll(n).First(p => p.Designation == n).ToCoreSection();

    private static ModelDocument Grid(int nx, int ny, double module, double depth, bool corners = false) =>
        GeneratorEdits.SpaceTruss(new Vec3(0, 0, 0), nx, ny, module, depth, Find(Chord), Find(Web), SteelGrades.MR250.ToCoreMaterial(), 0.15, 0.25, corners)
            .Apply(ModelDocument.Empty());

    [Fact]
    public void Gera_as_duas_malhas_as_diagonais_e_os_casos()
    {
        var d = Grid(6, 4, 2, 1.5);
        // Cima: 7·4 + 5·6 banzos; baixo: 5·4 + 6·3; diagonais: 4 por módulo.
        Assert.Equal(7 * 4 + 5 * 6 + 5 * 4 + 6 * 3 + 4 * 6 * 4, d.Members.Count);
        Assert.All(d.Members.Values, m => Assert.Equal(MemberBehavior.Truss, m.Behavior));
        // Contorno de cima: 2·(6 + 4) nós.
        Assert.Equal(20, d.Supports.Count);
        // Sobrecarga inteira na área de cima: 0,25 kN/m² × 12 m × 8 m.
        Assert.Equal(-0.25 * 12 * 8, d.LoadCases.Single(c => c.Name == "Q cobertura").Loads.OfType<NodalLoad>().Sum(l => l.Fz), 9);
        Assert.Equal(2, d.DeflectionGroups.Count);
        Assert.Equal(4, Grid(6, 4, 2, 1.5, corners: true).Supports.Count);
    }

    /// <summary>
    /// Um módulo só é uma pirâmide invertida: com P no nó de baixo e os quatro cantos apoiados, cada diagonal leva
    /// N = P/(4·sen α), com sen α = h/L e L = √(2·(a/2)² + h²) (equilíbrio do nó; Hibbeler, Structural Analysis, 10ª ed.,
    /// seção 3.7, treliças espaciais).
    /// </summary>
    [Fact]
    public void Piramide_de_um_modulo_da_a_forca_fechada_nas_diagonais()
    {
        var m = ModelBridge.ToModel(Grid(1, 1, 3, 2));
        var bottom = m.Nodes.Single(n => Math.Abs(n.Z) < 1e-9);
        var r = LinearStaticAnalysis.Run(m, new LoadCase("P").Add(new NodalLoad(bottom, Fz: -40)));
        var l = Math.Sqrt(2 * 1.5 * 1.5 + 2 * 2);
        var expected = 40 / (4 * (2 / l));
        foreach (var b in m.Members.Where(b => b.Start == bottom || b.End == bottom))
            Assert.Equal(expected, r.InternalForcesAt(b.Id, b.Length / 2).N, 6);
        Assert.Equal(40, r.Reactions.Sum(x => x.Fz), 6);
    }

    /// <summary>
    /// 12 m × 12 m em módulos de 2 m, 1,5 m de altura, apoiada no contorno, telhado de 0,15 kN/m² e sobrecarga de 0,25 kN/m²
    /// (ABNT NBR 8800:2024, B.5.1), combinações da NBR 8681:2025 geradas pelo programa: a análise fecha (sem mecanismo) e as
    /// reações somam a carga.
    /// </summary>
    [Fact]
    public void Malha_apoiada_no_contorno_fecha_o_equilibrio()
    {
        var d = Grid(6, 6, 2, 1.5);
        var m = ModelBridge.ToModel(d);
        var q = m.LoadCases.Single(c => c.Name == "Q cobertura");
        var r = LinearStaticAnalysis.Run(m, q);
        Assert.Equal(0.25 * 12 * 12, r.Reactions.Sum(x => x.Fz), 6);
        var (combos, notes, failed) = CombinationEdits.Nbr8681(d);
        Assert.False(failed, string.Join(" · ", notes));
        var set = AnalysisRunner.Run(d with { Combinations = [.. combos] }, 1, TestContext.Current.CancellationToken);
        Assert.True(set.States.Count > 0, string.Join(" · ", set.Messages.Select(x => x.Text)));
        var results = new SteelMemberDesigner().Check(set.Model!, new ResultDesignForces(set), cancellationToken: TestContext.Current.CancellationToken);
        var failing = results.Where(x => x.Status != CheckStatus.Ok).Select(x => $"{x.MemberId} {x.Status} {x.Utilization:P0} {x.Governing}").ToList();
        Assert.True(failing.Count == 0, string.Join(" · ", failing));
    }
}
