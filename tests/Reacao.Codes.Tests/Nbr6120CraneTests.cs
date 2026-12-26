using Reacao.Codes.Nbr;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests;

/// <summary>
/// Posições de ponte rolante (NBR 6120:2019, Anexo C). Dois caminhos de 12 m (duas vigas de 6 m) a y = 0 e y = 10,
/// ponte de duas rodas por lado a 3 m, rodas de 60 kN (trole) e 20 kN, impacto 25 %, transversal 8 kN e longitudinal
/// 6 kN por lado. Passo de 3 m: posições 0, 3, 6 e 9 m, com a roda que cairia sobre um apoio 1 cm ao lado (0,01, 2,99, 6,01 e 8,99); dois lados do trole e dois sentidos: 16 casos alternativos.
/// Em cada caso, a vertical soma 1,25·2·(60 + 20) = 200 kN; as horizontais atuam no mesmo sentido nos dois lados (2·8 kN transversal e 2·6 kN longitudinal), nos dois sentidos.
/// </summary>
public class Nbr6120CraneTests
{
    [Fact]
    public void CriticalPositionsAreWheelsOverSupportsAndBarreInEachSpan()
    {
        // Apoios a 0, 6 e 12 m, rodas a 0 e 3 m (resultante a 1,5 m), curso de 9 m. Roda 1 cm ao lado do apoio, para dentro do
        // vão em que está a outra: 0,01 e 6,01 (primeira roda) e 2,99 e 8,99 m (última): cortante e reação máximas.
        // Momento máximo (teorema de Barré; Süssekind, Curso de Análise Estrutural, vol. 1, linhas de influência): o meio
        // do vão fica a meia distância entre a roda e a resultante. Vão de 0 a 6: 3 − (1,5 + 0)/2 = 2,25 e
        // 3 − (1,5 + 3)/2 = 0,75; vão de 6 a 12: 8,25 e 6,75.
        Assert.Equal(new[] { 0.01, 0.75, 2.25, 2.99, 6.01, 6.75, 8.25, 8.99 }, Nbr6120Crane.CriticalPositions([0, 6, 12], [0, 3], 9));

        // Na posição 2,25 m, M sob a 1ª roda (P = 1 em cada): R_esq = (3,75 + 0,75)/6 = 0,75; M = 0,75·2,25 = 1,6875,
        // igual a 2P/L·(L/2 − a/4)² = 2/6·2,25², o máximo da viga biapoiada com duas cargas iguais.
        Assert.Equal(2.0 / 6 * 2.25 * 2.25, (3.75 + 0.75) / 6 * 2.25, 12);

        // Rodas a 4 m num vão de 6 m: uma roda no meio, P·L/4 = 1,5·P, passa das duas juntas, 2P/L·(L/2 − a/4)² = 1,33·P.
        // A primeira no meio é a posição 3 m, e a última, −1 m (fora do curso) no 1º vão e 5 m no 2º.
        var apart = Nbr6120Crane.CriticalPositions([0, 6, 12], [0, 4], 8);
        Assert.Contains(3, apart);
        Assert.Contains(5, apart);
    }

    [Fact]
    public void PositionsFormAnAlternativeGroup()
    {
        var steel = new Material("aço", 200e6, 0, 77e6);
        var s = new Section("VR", 1e-2, 1e-4, 1e-4, 1e-6);
        var m = new StructuralModel();
        for (var k = 0; k < 3; k++)
        {
            m.AddNode(k + 1, 6 * k, 0, 8);
            m.AddNode(k + 11, 6 * k, 10, 8);
        }

        var a = new[] { m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), s, steel)), m.AddMember(new Member(2, m.GetNode(2), m.GetNode(3), s, steel)) };
        var b = new[] { m.AddMember(new Member(11, m.GetNode(11), m.GetNode(12), s, steel)), m.AddMember(new Member(12, m.GetNode(12), m.GetNode(13), s, steel)) };
        var crane = new CraneWheels(new[] { 0.0, 3.0 }, 60, 20, 0.25, 8, 6);
        var group = Nbr6120Crane.AddPositions(m, a, b, crane, 3.0);

        Assert.Equal(LoadGroupRelation.Alternative, group.Relation);
        Assert.Equal(16, group.Cases.Count);
        Assert.All(group.Cases, c =>
        {
            Assert.Equal(-200, c.PointLoads.Where(l => l.Direction == LoadDirection.GlobalZ).Sum(l => l.Value), 9);
            var sign = c.Name.Contains("H+", StringComparison.Ordinal) ? 1 : -1;
            Assert.Equal(sign * 2 * 8, c.PointLoads.Where(l => l.Direction == LoadDirection.GlobalY).Sum(l => l.Value), 9);
            Assert.Equal(sign * 2 * 6, c.PointLoads.Where(l => l.Direction == LoadDirection.GlobalX).Sum(l => l.Value), 9);
        });

        // Última posição: rodas em 8,99 m e 11,99 m; a primeira cai na barra 2 a 2,99 m do início; trole em A: 75 kN em A.
        var last = group.Cases.Last(c => c.Name.EndsWith("trole em A, H+", StringComparison.Ordinal));
        Assert.Contains(last.PointLoads, l => l.Member.Id == 2 && l.Direction == LoadDirection.GlobalZ && Math.Abs(l.Position - 2.99) < 1e-9 && Math.Abs(l.Value + 75) < 1e-9);
        Assert.Contains(last.PointLoads, l => l.Member.Id == 12 && l.Direction == LoadDirection.GlobalZ && Math.Abs(l.Value + 25) < 1e-9);
        // A descrição do caso mostra as cargas adotadas a quem assina o memorial.
        Assert.Equal("Ponte rolante (NBR 6120, Anexo C): 2 rodas por lado, 60 kN por roda no lado do trole e 20 kN no outro, mais o impacto de 25% nas rodas; transversal 8 kN e longitudinal 6 kN por lado.", last.Description);

        Assert.Throws<ArgumentException>(() => Nbr6120Crane.AddPositions(m, a, new[] { b[1], b[0] }, crane, 3.0, "X"));
    }
}
