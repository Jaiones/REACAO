using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Laje lisa protendida de acesso aberto refeita no Reação: E. L. Faria, "Projeto de lajes planas protendidas via método
/// dos elementos finitos e pórticos equivalentes", dissertação, UFMG, 2004 (repositorio.ufmg.br), exemplo 01, itens 8.1 e 8.2.
/// Laje de 28,4 × 28,4 m e 19 cm, 16 pilares de 60 × 60 cm a cada 8 m com balanços de 2,2 m, cordoalhas não aderentes de
/// 120 kN constantes. Os números comparados são os do ADAPT-Floor (elementos finitos). Diferenças aceitas e causas:
/// "Terceira rodada de projetos de acesso aberto" em docs/validacao.md.
/// </summary>
public sealed class OpenAccessPrestressedSlabTests
{
    private const double W = 28.4, H = 0.19, Step = 0.4, Strand = 120, Edge = 95;

    // Altura do cabo (mm) a s metros da borda. v: borda, topo do 1º pilar, 1º vão, topo do 2º pilar, vão central.
    private static double Height(double s, double[] v, bool banded)
    {
        if (s > W / 2)
            s = W - s;
        if (s <= 2.2)
            return v[0] + (v[1] - v[0]) * (s / 2.2) * (s / 2.2);
        var first = s <= 10.2;
        var t = s - (first ? 2.2 : 10.2);
        var top = first && t <= 4 ? v[1] : v[3];
        var low = first ? v[2] : v[4];
        var d = t <= 4 ? t : 8 - t;
        // Distribuídos: parábola reversa com inflexão a ℓ/10. Concentrados: reto sobre o apoio e parábola no vão; o texto não
        // dá o comprimento do trecho reto, tomado também como ℓ/10.
        if (banded)
            return d <= 0.8 ? top : low + (top - low) * Math.Pow((4 - d) / 3.2, 2);
        return d <= 0.8 ? top - 0.2 * (top - low) * Math.Pow(d / 0.8, 2) : low + 0.8 * (top - low) * Math.Pow((4 - d) / 3.2, 2);
    }

    [Fact]
    public void Flat_slab_moments_and_stresses_match_the_published_finite_element_model()
    {
        const double e = 25.74296e6;
        var slab = new Material("C30", e, 25, e / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };
        var column = new Material("C30 sem peso", e, 0, e / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };
        var section = new Section("60x60", 0.36, 0.0108, 0.0108, 0.0182) { Bounds = new SectionBounds(-0.3, 0.3, -0.3, 0.3) };
        var m = new StructuralModel();
        var id = 1;
        var member = 1;
        double[] lines = [2.2, 10.2, 18.2, 26.2];
        foreach (var x in lines)
        foreach (var y in lines)
        {
            // O pé-direito não é dado: 3 m em cima e embaixo; com 2 ou 4 m os momentos mudam menos de 1 %.
            var (foot, head, top) = (m.AddNode(id++, x, y, -3), m.AddNode(id++, x, y, 0), m.AddNode(id++, x, y, 3));
            m.AddSupport(Support.Fixed(foot));
            m.AddSupport(Support.Fixed(top));
            m.AddMember(new Member(member++, foot, head, section, column) { Design = new MemberDesign { Role = MemberRole.Column } });
            m.AddMember(new Member(member++, head, top, section, column) { Design = new MemberDesign { Role = MemberRole.Column } });
        }

        double[] points = [.. Enumerable.Range(0, 72).Select(i => Math.Round(i * Step, 6))];
        var tendons = new List<SlabTendon>();
        void Add(bool alongX, double at, double strands, double[] v) => tendons.Add(new SlabTendon($"{(alongX ? 'X' : 'Y')}{at}",
            [.. points.Select(s => alongX ? new Vector3(s, at, 0) : new Vector3(at, s, 0))],
            [.. points.Select(s => (Height(s, v, !alongX) - Edge) / 1000)], strands * Strand, "P") { Area = strands * 99e-6 });
        double[] line1 = [95, 145, 35, 155, 35], line2 = [95, 145, 35, 155, 40], line5 = [95, 140, 40, 150, 45], line6 = [95, 140, 35, 155, 45];
        foreach (var y in new[] { 0.2, 1.2, 2.2, 3.4, 4.6, 5.8 })
        {
            Add(true, y, 3, line1);
            Add(true, W - y, 3, line1);
        }

        foreach (var (y, n) in new[] { (6.6, 3), (7.8, 3), (9.0, 3), (10.2, 2), (11.4, 3), (12.6, 3), (13.8, 3) })
        {
            Add(true, y, n, line2);
            Add(true, W - y, n, line2);
        }

        foreach (var d in new[] { -0.4, -0.2, 0, 0.2, 0.4 })
        {
            Add(false, 2.2 + d, 18 / 5.0, line5);
            Add(false, 26.2 + d, 18 / 5.0, line5);
            Add(false, 10.2 + d, 20 / 5.0, line6);
            Add(false, 18.2 + d, 20 / 5.0, line6);
        }

        m.SetPlate(new Plate(1, [new(0, 0, 0), new(W, 0, 0), new(W, W, 0), new(0, W, 0)], H, slab, Step) { LocalAxisX = new Vector3(1, 0, 0), Tendons = tendons });
        var g = m.AddLoadCase(new LoadCase("G", includeSelfWeight: true));
        g.Add(new PlatePressure(1, -2));
        // Alvenaria de 5 kN/m na borda.
        foreach (var x in points)
        foreach (var y in points.Where(y => x == 0 || x == points[^1] || y == 0 || y == points[^1]))
            g.Add(new NodalLoad(m.AddNode(id++, x, y, 0), Fz: -5 * Step));
        var q = m.AddLoadCase(new LoadCase("Q"));
        q.Add(new PlatePressure(1, -2));
        var p = m.AddLoadCase(new LoadCase("P"));
        m.AddCombination(new LoadCombination("ELU", [(g, 1.4), (q, 1.7), (p, 1.0)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("ELS", [(g, 1), (q, 1), (p, 1)]) { Kind = CombinationKind.ServiceRare });
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        var ultimate = set.States.First(s => s.Name == "ELU").State!;
        var service = set.States.First(s => s.Name == "ELS").State!;

        // Md (sem o isostático), N e M de serviço de uma fila de cascas entre a e b. A casca cortada pela divisa entra pela
        // parte dentro da faixa, como no dimensionamento do Reação.
        (double Md, double N, double M) Row(char direction, double station, double a, double b)
        {
            var alongX = direction == 'x';
            double md = 0, n = 0, ms = 0;
            foreach (var s in set.Model!.Shells)
            {
                var (x, y) = (s.Nodes.Average(k => k.X), s.Nodes.Average(k => k.Y));
                if (Math.Abs((alongX ? x : y) - station) > 1e-4)
                    continue;
                var (from, to) = (s.Nodes.Min(k => alongX ? k.Y : k.X), s.Nodes.Max(k => alongX ? k.Y : k.X));
                var width = Math.Min(to, b) - Math.Max(from, a);
                if (width <= 0)
                    continue;
                var (fu, fs) = (ultimate.Shell(s.Id), service.Shell(s.Id));
                md += (alongX ? fu.Mx : fu.My) * width;
                n += (alongX ? fs.Nx : fs.Ny) * width;
                ms += (alongX ? fs.Mx : fs.My) * width;
            }

            foreach (var t in tendons.Where(t => t.Name[0] == char.ToUpperInvariant(direction)))
            {
                // Cabo na divisa: metade para cada faixa.
                var at = alongX ? t.Path[0].Y : t.Path[0].X;
                if (at < a - 1e-6 || at > b + 1e-6)
                    continue;
                var share = (a > 1e-6 && at < a + 1e-6) || (b < W - 1e-6 && at > b - 1e-6) ? 0.5 : 1;
                var i = (int)Math.Floor(station / Step + 1e-9);
                var k = station / Step - i;
                md -= share * t.JackingForce * (t.Eccentricities[i] * (1 - k) + t.Eccentricities[i + 1] * k);
            }

            return (md, n, ms);
        }

        (double Md, double Top, double Bottom) At(char direction, double station, double a, double b)
        {
            var stations = set.Model!.Shells.Select(s => Math.Round(s.Nodes.Average(k => direction == 'x' ? k.X : k.Y), 5)).Distinct().Order().ToList();
            var (s0, s1) = (stations.Last(s => s <= station + 1e-6), stations.First(s => s >= station - 1e-6));
            var (r0, r1) = (Row(direction, s0, a, b), Row(direction, s1, a, b));
            var k = s1 > s0 ? (station - s0) / (s1 - s0) : 0;
            var (n, ms) = (r0.N + (r1.N - r0.N) * k, r0.M + (r1.M - r0.M) * k);
            var (axial, bending) = (n / ((b - a) * H) / 1000, 6 * ms / ((b - a) * H * H) / 1000);
            return (r0.Md + (r1.Md - r0.Md) * k, axial - bending, axial + bending);
        }

        // Tabelas 8.1 a 8.8, linhas "MEF": balanço, 1º vão (esquerda, meio, direita) e vão central (esquerda, meio), nas faces
        // dos pilares. Md em kN·m na faixa inteira; tensões em MPa no topo e na base.
        double[] places = [1.9, 2.5, 6.2, 9.9, 10.5, 14.2];
        foreach (var (direction, a, b, md, top, bottom) in new[]
                 {
                     ('x', 0.0, 6.2, new double[] { -238, -277, 271, -352, -342, 244 }, new[] { 0.4, 0.5, -3.5, 1.4, 1.2, -3.0 }, new[] { -4.0, -4.1, 0.1, -4.9, -4.7, -0.3 }),
                     ('x', 6.2, 14.2, [-298, -333, 333, -424, -417, 298], [0.8, 0.7, -3.5, 1.5, 1.4, -3.2], [-3.9, -3.9, 0.2, -4.2, -4.7, -0.2]),
                     ('y', 0.0, 6.2, [-238, -290, 255, -373, -366, 223], [0.5, 0.9, -3.4, 1.7, 1.8, -3.0], [-4.1, -4.6, -0.2, -5.3, -5.2, -0.6]),
                     ('y', 6.2, 14.2, [-298, -344, 315, -447, -442, 272], [0.8, 1.0, -3.2, 1.7, 1.6, -3.0], [-4.0, -4.2, -0.1, -5.0, -5.0, -0.4]),
                 })
        {
            for (var i = 0; i < places.Length; i++)
            {
                // Na face interna do 1º pilar (2,5 m) o negativo sai até 9 % menor e o vão até 5 % maior; no resto, até 5 %.
                var r = At(direction, places[i], a, b);
                Assert.Equal(md[i], r.Md, (i == 1 ? 0.095 : 0.055) * Math.Abs(md[i]));
                Assert.Equal(top[i], r.Top, 0.7);
                Assert.Equal(bottom[i], r.Bottom, 0.75);
            }
        }

        // O dimensionamento por faixas usa estes mesmos momentos: Md da linha = Md somado aqui, na estação que governa.
        var rows = SlabChecks.PrestressedUltimate(m, set);
        Assert.NotEmpty(rows);
        // Nas faces dos pilares, a reta pelas duas filas do vão mais perto dela.
        double Design(char direction, double station, double a, double b)
        {
            if (lines.SelectMany(l => new[] { (At: l - 0.3, Side: -1), (At: l + 0.3, Side: 1) }).FirstOrDefault(f => Math.Abs(f.At - station) < 1e-3) is not { Side: not 0 } face)
                return Row(direction, station, a, b).Md;
            var near = set.Model!.Shells.Select(s => Math.Round(s.Nodes.Average(k => direction == 'x' ? k.X : k.Y), 5)).Distinct()
                .Where(s => face.Side * (s - station) > -1e-3).OrderBy(s => face.Side * s).Take(2).ToList();
            var (m0, m1) = (Row(direction, near[0], a, b).Md, Row(direction, near[1], a, b).Md);
            return m0 + (m1 - m0) * (station - near[0]) / (near[1] - near[0]);
        }

        Assert.All(rows, r => Assert.Equal(r.Top ? -r.Md : r.Md, Design(r.Direction, r.Station, r.From, r.To), 1e-6 * r.Md + 1e-6));

        // O negativo que arma a laje, nas faces internas do 1º pilar e do 2º: até 11 % e até 5 % abaixo do publicado (o
        // pilar é um ponto no modelo). Na fila de cascas ao lado da face, que dimensionava antes, a do 1º pilar ficava uns 30 % abaixo.
        foreach (var (direction, a, b, first, second) in new[] { ('x', 0.0, 6.2, 277, 352), ('x', 6.2, 14.2, 333, 424), ('y', 0.0, 6.2, 290, 373), ('y', 6.2, 14.2, 344, 447) })
        {
            Assert.InRange(-Design(direction, 2.5, a, b), 0.89 * first, 1.05 * first);
            Assert.InRange(-Design(direction, 9.9, a, b), 0.95 * second, 1.05 * second);
        }
    }
}
