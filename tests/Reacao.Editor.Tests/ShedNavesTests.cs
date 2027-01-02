using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

public sealed class ShedNavesTests
{
    [Fact]
    public void Duas_naves_dividem_a_fila_do_meio_sem_parede()
    {
        var one = GeneratorEdits.ShedLines(new Vec3(0, 0, 0), 15, [6, 6], 6, 7, 3, sagRods: 1, girtSpaces: 3, gableEnds: true);
        var two = GeneratorEdits.ShedLines(new Vec3(0, 0, 0), 15, [6, 6], 6, 7, 3, sagRods: 1, girtSpaces: 3, gableEnds: true, naves: 2);
        bool Middle(GeneratorEdits.ShedLine l) => Math.Abs(l.Start.X - 15) < 1e-9 && Math.Abs(l.End.X - 15) < 1e-9;

        // Fila do meio: sem longarina nem corrente. O pilar se divide na escora longitudinal a meia altura e, nos pórticos das
        // pontas, também nas 2 longarinas do oitão, e no pé do X, 5 cm acima da base (3 + 5 + 5 trechos, uma peça por pórtico). Escora em cada módulo e X nos
        // módulos das pontas (aqui os dois), abaixo e acima da escora, para o pilar não ficar livre na altura toda fora do plano do pórtico.
        var middle = two.Where(Middle).ToList();
        var columns = middle.Where(l => l.Role == MemberRole.Column && !l.Post).ToList();
        Assert.Equal(5 + 3 + 5, columns.Count);
        Assert.Equal(3, columns.Select(l => l.Piece).Distinct().Count());
        Assert.DoesNotContain(columns, l => l.Piece < 0);
        Assert.DoesNotContain(middle, l => l.Girt || l.SagRod);
        Assert.Equal(2, middle.Count(l => l.Strut && Math.Abs(l.Start.Z - 3) < 1e-9 && Math.Abs(l.End.Z - 3) < 1e-9));
        Assert.Equal(8, middle.Count(l => l.Role == MemberRole.Tie)); // dois módulos × X abaixo e acima da escora
        Assert.DoesNotContain(one, l => l.Strut);
        // Terça do beiral do meio uma vez por trecho de corrente (2 módulos × 2 trechos).
        Assert.Equal(4, middle.Count(l => l.Role == MemberRole.Purlin && Math.Abs(l.Start.Z - 6) < 1e-9));

        // Nada repetido e peças sem colisão entre naves.
        Assert.Equal(two.Count, two.DistinctBy(l => (Math.Round(l.Start.X, 6), Math.Round(l.Start.Y, 6), Math.Round(l.Start.Z, 6), Math.Round(l.End.X, 6), Math.Round(l.End.Y, 6), Math.Round(l.End.Z, 6))).Count());
        var pieces = two.Where(l => l.Piece >= 0).GroupBy(l => l.Piece).ToList();
        Assert.All(pieces, g => Assert.Single(g.Select(l => l.Role).Distinct()));
        Assert.True(pieces.Count > one.Where(l => l.Piece >= 0).Select(l => l.Piece).Distinct().Count());

        // Parede externa da 2ª nave igual à da 1ª nave sozinha.
        Assert.Equal(one.Count(l => l.Girt && Math.Abs(l.Start.X - 15) < 1e-9), two.Count(l => l.Girt && Math.Abs(l.Start.X - 30) < 1e-9 && Math.Abs(l.End.X - 30) < 1e-9));
        Assert.Throws<ArgumentException>(() => GeneratorEdits.ShedLines(new Vec3(0, 0, 0), 15, [6], 6, 7, 3, naves: 0));
    }

    [Fact]
    public void Mezanino_tem_vigas_biapoiadas_pilares_proprios_e_criterios()
    {
        var w = SampleModels.Frame().Members.First();
        var d = GeneratorEdits.Shed(new Vec3(0, 0, 0), 20, [6, 6], 8, 9, 3, w.Section, w.Section, w.Section, w.Section, w.Material, SupportType.Pinned,
            girtSpaces: 3, mezzanineWidth: 6, mezzanineHeight: 3.5).Apply(Reacao.Editor.Document.ModelDocument.Empty());
        var floor = d.Members.Values.Where(m => m.Criterion?.Name.StartsWith("Mezanino · vigas") == true).ToList();
        var posts = d.Members.Values.Where(m => m.Criterion?.Name == "Mezanino · pilares").ToList();
        // 3 pórticos × 3 trechos da principal (6 m em 2,5 m no máximo) + 2 módulos × 4 secundárias.
        Assert.Equal(3 * 3 + 2 * 4, floor.Count);
        // 3 pilares, todos num vão com X: cada um partido 5 cm acima da base, no pé do X.
        Assert.Equal(6, posts.Count);
        Assert.Equal(3, posts.Count(m => Math.Abs(Math.Max(m.Start.Z, m.End.Z) - 0.05) < 1e-9));
        Assert.All(d.Members.Values.Where(m => m.Design?.Role is MemberRole.Brace or MemberRole.Tie && Math.Abs(m.Start.X - 6) < 1e-9 && Math.Abs(m.End.X - 6) < 1e-9),
            m => Assert.Equal(0.05, Math.Min(m.Start.Z, m.End.Z), 9));
        Assert.All(floor, m => Assert.Equal(3.5, m.Start.Z, 6));
        Assert.Equal(350, d.DesignCriteria.Single(c => c.Name == "Mezanino · vigas secundárias").Design.Deflection!.Total!.Ratio);
        Assert.Equal(9, floor.Count(m => m.Criterion!.Name == "Mezanino · vigas principais"));
        // Secundária biapoiada; principal biapoiada só nas pontas da peça e travada nas secundárias.
        var secondary = floor.First(m => Math.Abs(m.Start.X - m.End.X) < 1e-9);
        Assert.Equal((EndConnection.Pinned, EndConnection.Pinned), (secondary.ConnectionAtStart, secondary.ConnectionAtEnd));
        var main = floor.Where(m => Math.Abs(m.Start.Y) < 1e-9 && Math.Abs(m.End.Y) < 1e-9).OrderBy(m => m.Start.X).ToList();
        Assert.Equal(EndConnection.Pinned, main[0].ConnectionAtStart);
        Assert.Equal(new EndConnection(My: 0), main[^1].ConnectionAtEnd); // eixo fraco segura o giro do pilar do mezanino
        Assert.NotEqual(EndConnection.Pinned, main[1].ConnectionAtStart);
        Assert.Equal(["lateralBuckling.top"], main[0].Criterion!.Own);
        // Pilar da esquerda dividido na altura do mezanino; o pé do pilar do mezanino tem apoio.
        Assert.Contains(d.Members.Values, m => m.Design?.Role == MemberRole.Column && m.Start.X < 1e-9 && Math.Abs(m.End.Z - 3.5) < 1e-9);
        Assert.Contains(d.Supports.Keys, id => Math.Abs(d.Nodes[id].X - 6) < 1e-9 && d.Nodes[id].Z < 1e-9);
        // Pórtico e mezanino em grupos separados na troca pelo mais leve.
        Assert.Contains(Reacao.Editor.Catalog.GroupOptimizer.ByRole(d), g => g.Name.EndsWith("Mezanino · vigas principais"));
        Assert.Throws<ArgumentException>(() => GeneratorEdits.ShedLines(new Vec3(0, 0, 0), 20, [6], 8, 9, 3, mezzanineWidth: 6, mezzanineHeight: 8));
    }

    [Fact]
    public void Telha_de_aco_e_longarina_do_oitao_em_furo_oblongo()
    {
        var w = SampleModels.Frame().Members.First();
        var d = GeneratorEdits.Shed(new Vec3(0, 0, 0), 20, [6, 6], 6, 7, 3, w.Section, w.Section, w.Section, w.Section, w.Material, SupportType.Pinned,
            girtSpaces: 3, gableEnds: true, simplySupportedPurlins: true, steelSheeting: true).Apply(Reacao.Editor.Document.ModelDocument.Empty());
        // Terças e longarinas no critério com o Anexo F da NBR 14762 (telha presa na mesa externa).
        var c = d.DesignCriteria.Single(x => x.Name == "Galpão · terças e longarinas");
        Assert.Equal("true", c.Options!["coldFormed.panelOnTensionFlange"]);
        Assert.All(d.Members.Values.Where(m => m.Design?.Role == MemberRole.Purlin), m => Assert.Equal(c.Name, m.Criterion?.Name));
        // Longarina do oitão que chega ao pilar da direita: sem força axial (não amarra a abertura do pórtico) e rotulada.
        var gable = d.Members.Values.Where(m => m.RollAngle != 0 && m.Design?.Role == MemberRole.Purlin && m.Start.Y == 0 && m.End.Y == 0).ToList();
        var right = gable.Where(m => Math.Abs(m.End.X - 20) < 1e-9).ToList();
        Assert.Equal(2, right.Count);
        Assert.All(right, m => Assert.Equal(new EndConnection(Fx: 0, My: 0, Mz: 0), m.ConnectionAtEnd));
        Assert.All(gable.Except(right), m => Assert.True(double.IsPositiveInfinity(m.ConnectionAtEnd.Fx)));
    }
}
