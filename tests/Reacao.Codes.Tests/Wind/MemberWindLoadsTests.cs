using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Vento em barras por área de sombra (8.3 e 8.5 da ABNT NBR 6123:2023): Fa = Ca·q·Ae, com Ae a projeção das barras
/// no plano perpendicular ao vento. Conferido em solução fechada: a resultante das cargas é Ca·q·Ae.
/// </summary>
public class MemberWindLoadsTests
{
    private static readonly Material Steel = new("aço", 200e6, 0, 77e6);

    // Seção retangular de 0,10 m em y local e 0,20 m em z local.
    private static readonly Section Box = Section.Plane("caixa", 1e-3, 1e-5) with { Bounds = new SectionBounds(-0.05, 0.05, -0.10, 0.10) };

    private static Member Bar(int id, double x0, double y0, double z0, double x1, double y1, double z1, Section? s = null) =>
        new(id, new Node(2 * id, x0, y0, z0), new Node(2 * id + 1, x1, y1, z1), s ?? Box, Steel);

    /// <summary>
    /// Barra horizontal ao longo de Y, vento em X: x local = Y, y local = −X, z local = Z. O vento vê a altura (z local),
    /// c = 0,20 m, sen α = 1: q·Ca·c = 1·2·0,2 = 0,4 kN/m em X.
    /// </summary>
    [Fact]
    public void HorizontalBarAcrossTheWind()
    {
        var w = MemberWindLoads.Lattice("V", [Bar(1, 0, 0, 0, 0, 5, 0)], ca: 2.0, pressure: _ => 1.0, direction: 0);
        var load = Assert.Single(w.Case.UniformLoads);
        Assert.Equal(LoadDirection.GlobalX, load.Direction);
        Assert.Equal(0.4, load.Value, 1e-12);
        Assert.Equal(1.0, w.ShadowArea, 1e-12);
        Assert.Equal(LoadNature.Wind, w.Case.Nature);
    }

    /// <summary>Barra paralela ao vento não recebe carga; diagonal a 45° no plano XZ projeta ℓ·sen 45°.</summary>
    [Fact]
    public void InclinationUsesSine()
    {
        var w = MemberWindLoads.Lattice("V", [Bar(1, 0, 0, 0, 5, 0, 0), Bar(2, 0, 0, 0, 3, 0, 3)], 1.0, _ => 1.0, 0);
        var load = Assert.Single(w.Case.UniformLoads);
        Assert.Equal(2, load.Member.Id);
        // Diagonal em XZ: a seção vista pelo vento é a largura em y local (0,10 m), que fica horizontal.
        Assert.Equal(0.10 * Math.Sqrt(0.5), load.Value, 1e-12);
        Assert.Equal(0.10 * 3, w.ShadowArea, 1e-12);
    }

    /// <summary>Vento oblíquo: a carga se divide em X e Y e a resultante é Ca·q·c·sen α na direção do vento.</summary>
    [Fact]
    public void ObliqueWindSplitsIntoXAndY()
    {
        var w = MemberWindLoads.Lattice("V", [Bar(1, 0, 0, 0, 0, 0, 4)], 1.5, z => 2.0, 30);
        Assert.Equal(2, w.Case.UniformLoads.Count);
        var fx = w.Case.UniformLoads.Single(l => l.Direction == LoadDirection.GlobalX).Value;
        var fy = w.Case.UniformLoads.Single(l => l.Direction == LoadDirection.GlobalY).Value;
        // Pilar vertical: y local = Y, z local = −X; vento a 30° vê 0,10·cos 30° + 0,20·sen 30°.
        var c = 0.10 * Math.Cos(Math.PI / 6) + 0.20 * 0.5;
        Assert.Equal(1.5 * 2.0 * c, Math.Sqrt(fx * fx + fy * fy), 1e-12);
        Assert.Equal(Math.Tan(Math.PI / 6), fy / fx, 1e-12);
    }

    [Fact]
    public void PressureIsTakenAtMidHeight()
    {
        var w = MemberWindLoads.Lattice("V", [Bar(1, 0, 0, 2, 0, 0, 6)], 1.0, z => z, 0);
        // Pilar com vento em X vê a largura em y local (0,10 m); q no meio, z = 4.
        Assert.Equal(4 * 0.10, Assert.Single(w.Case.UniformLoads).Value, 1e-12);
    }

    [Fact]
    public void TubeUsesItsDiameter()
    {
        var catalog = ProfileCatalogs.All.First(c => c.Profiles.Any(p => p.Shape == ProfileShape.CircularTube));
        var tube = catalog.Profiles.First(p => p.Shape == ProfileShape.CircularTube);
        var section = tube.ToCoreSection() with { Profile = new CatalogReference(catalog.Name, tube.Designation) };
        var w = MemberWindLoads.Lattice("V", [Bar(1, 0, 0, 0, 0, 0, 3, section)], 1.0, _ => 1.0, 45);
        Assert.Equal(tube["d"] / 1000, w.ShadowArea / 3, 1e-9); // catálogo em mm
    }

    [Fact]
    public void SectionWithoutBoundsIsSkippedWithWarning()
    {
        var w = MemberWindLoads.Lattice("V", [Bar(1, 0, 0, 0, 0, 5, 0, Section.Plane("x", 1e-3, 1e-5))], 1.0, _ => 1.0, 0);
        Assert.Empty(w.Case.UniformLoads);
        Assert.Single(w.Warnings);
    }

    /// <summary>q(z) = 0,613·(V0·S1·S2·S3)²: V0 = 40, Cat. II, classe B, z = 10 m, grupo 2.</summary>
    [Fact]
    public void PressureFollowsS2()
    {
        var code = Nbr6123.Edition2023;
        var q = MemberWindLoads.Pressure(code, 40, 1.0, TerrainCategory.II, BuildingClass.B, 2, groundZ: 1);
        var s2 = code.S2(TerrainCategory.II, BuildingClass.B, 10).Value;
        var s3 = code.S3(2).Value;
        Assert.Equal(0.613 * Math.Pow(40 * s2 * s3, 2) / 1000, q(11), 1e-9);
    }

    private static readonly Section Square = Section.Plane("quadrada", 1e-2, 1e-5) with { Bounds = new SectionBounds(-0.05, 0.05, -0.05, 0.05) };

    // Treliça plana no plano y = cte: banzos de 10 m, montantes de 1 m em x = 0, 5 e 10, diagonais em V.
    private static IEnumerable<Member> Truss(int first, double y) =>
    [
        Bar(first, 0, y, 0, 10, y, 0, Square), Bar(first + 1, 0, y, 1, 10, y, 1, Square),
        Bar(first + 2, 0, y, 0, 0, y, 1, Square), Bar(first + 3, 5, y, 0, 5, y, 1, Square), Bar(first + 4, 10, y, 0, 10, y, 1, Square),
        Bar(first + 5, 0, y, 0, 5, y, 1, Square), Bar(first + 6, 5, y, 1, 10, y, 0, Square),
    ];

    /// <summary>
    /// Duas treliças paralelas (8.3 e 8.4), conferidas à mão: barras de 0,10 m, L = 2·10 + 3·1 + 2·√26 = 33,198 m,
    /// Ae = 3,3198 m², contorno 10 × 1 = 10 m², φ = 0,332. Figura 12 (faces planas): Ca = 1,684. Figura 14 com
    /// e/hb = 2/1 = 2: patamar 0,4 e η = 1,1 − 0,7·0,332/0,6 = 0,7127. Com q = 1: F1 = 1,684·3,3198 = 5,590 kN e
    /// F2 = 0,7127·5,590 = 3,984 kN.
    /// </summary>
    [Fact]
    public void Duas_trelicas_paralelas_conferidas_a_mao()
    {
        var w = MemberWindLoads.PlaneLattices("V", Truss(1, 0).Concat(Truss(11, 2)), Nbr6123.Edition2023, _ => 1.0, 90);
        Assert.All(w.Case.UniformLoads, l => Assert.Equal(LoadDirection.GlobalY, l.Direction));
        double F(int from) => w.Case.UniformLoads.Where(l => l.Member.Id >= from && l.Member.Id < from + 7).Sum(l => l.Value * l.Member.Length);
        var ae = 0.1 * (23 + 2 * Math.Sqrt(26));
        Assert.Equal(1.684 * ae, F(1), 2e-3);
        Assert.Equal(0.7127 * 1.684 * ae, F(11), 2e-3);
        Assert.Equal(2 * ae, w.ShadowArea, 1e-9);
        Assert.Contains(w.Warnings, t => t.Contains("φ = 0,332") || t.Contains("φ = 0.332"));
    }

    [Fact]
    public void Reticulado_paralelo_ao_vento_e_recusado() =>
        Assert.Throws<ArgumentException>(() => MemberWindLoads.PlaneLattices("V", Truss(1, 0), Nbr6123.Edition2023, _ => 1.0, 0));

    // Torre quadrada 2 × 2 m, 4 m de altura: 4 montantes, horizontais em z = 0, 2 e 4 e uma diagonal por painel em cada face.
    private static List<Member> SquareTower()
    {
        var corners = new[] { (0.0, 0.0), (2.0, 0.0), (2.0, 2.0), (0.0, 2.0) };
        var list = new List<Member>();
        var id = 1;
        for (var k = 0; k < 4; k++)
        {
            var (x0, y0) = corners[k];
            var (x1, y1) = corners[(k + 1) % 4];
            list.Add(Bar(id++, x0, y0, 0, x0, y0, 4, Square));
            foreach (var z in new[] { 0.0, 2, 4 }) list.Add(Bar(id++, x0, y0, z, x1, y1, z, Square));
            list.Add(Bar(id++, x0, y0, 0, x1, y1, 2, Square));
            list.Add(Bar(id++, x1, y1, 2, x0, y0, 4, Square));
        }
        return list;
    }

    /// <summary>
    /// Torre quadrada (8.5), conferida à mão. Face de barlavento (x = 0): 2 montantes de 4 m, 3 horizontais de 2 m e
    /// 2 diagonais de 2√2 m; Ae = 0,1·19,657 = 1,9657 m² sobre 8 m², φ = 0,2457. Figura 15: Ca = 2,717; Fa = Ca·q·Ae
    /// = 5,341 kN com q = 1. A 45° (vento na diagonal), Kα = 1,16: Fa = 6,196 kN, repartido pela Tabela 30.
    /// </summary>
    [Fact]
    public void Torre_quadrada_conferida_a_mao()
    {
        static double Resultant(MemberWindCase w)
        {
            var fx = w.Case.UniformLoads.Where(l => l.Direction == LoadDirection.GlobalX).Sum(l => l.Value * l.Member.Length);
            var fy = w.Case.UniformLoads.Where(l => l.Direction == LoadDirection.GlobalY).Sum(l => l.Value * l.Member.Length);
            return Math.Sqrt(fx * fx + fy * fy);
        }
        var ae = 0.1 * (8 + 6 + 4 * Math.Sqrt(2));
        var w0 = MemberWindLoads.Tower("V", SquareTower(), Nbr6123.Edition2023, TowerSection.Square, _ => 1.0, 0);
        Assert.Equal(ae, w0.ShadowArea, 1e-9);
        Assert.Equal(2.717 * ae, Resultant(w0), 3e-3);
        // Tabela 30, vento na face: e/h = 2/2 = 1 (patamar 0,3), η = 1,1 − 0,8·0,2457/0,6 = 0,7724; face x = 0 leva
        // 1/(1 + η) = 0,5642 de Fa e a de trás 0,4358.
        double Face(MemberWindCase w, double x) => w.Case.UniformLoads.Where(l => l.Member.Start.X == x && l.Member.End.X == x).Sum(l => l.Value * l.Member.Length);
        Assert.Equal(0.5642 * 2.717 * ae, Face(w0, 0), 3e-3);
        Assert.Equal(0.4358 * 2.717 * ae, Face(w0, 2), 3e-3);
        // Na diagonal, Kα = 1,16 e as faces da Tabela 30 (0,20 + 0,20 e 0,15 + 0,15 em n e em t) somam 0,7·√2 = 0,990 de Fa.
        var w45 = MemberWindLoads.Tower("V", SquareTower(), Nbr6123.Edition2023, TowerSection.Square, _ => 1.0, 45);
        Assert.Equal(0.7 * Math.Sqrt(2) * 1.16 * 2.717 * ae, Resultant(w45), 4e-3);
        // Fora dos desenhos da tabela, a força vai a todas as barras: resultante Ca·Kα·q·Ae, com Kα = 1,16 de 20° a 45°.
        var w30 = MemberWindLoads.Tower("V", SquareTower(), Nbr6123.Edition2023, TowerSection.Square, _ => 1.0, 30);
        Assert.Equal(1.16 * 2.717 * ae, Resultant(w30), 4e-3);
    }

    /// <summary>
    /// Barra isolada de seção sem perfil (retângulo envolvente 0,10 × 0,20, c = 0,20 e razão 0,5 = coluna do retângulo da
    /// Tabela 26). Horizontal ao longo de Y com vento em X: α = 0°, Cx = 2,1, F = 2,1·1·0,20 = 0,42 kN/m. Com o vento a
    /// 45° em planta, a componente normal dá sen² 45° = 0,5: 0,21 kN/m. Vento ao longo da barra: sem carga.
    /// </summary>
    [Fact]
    public void Barra_isolada_retangular_pela_Tabela_26()
    {
        var bar = Bar(1, 0, 0, 0, 0, 5, 0);
        var w0 = MemberWindLoads.IsolatedBars("V", [bar], Nbr6123.Edition2023, _ => 1.0, 0);
        var l = Assert.Single(w0.Case.UniformLoads);
        Assert.Equal(LoadDirection.GlobalX, l.Direction);
        Assert.Equal(0.42, l.Value, 1e-9);
        var w45 = MemberWindLoads.IsolatedBars("V", [bar], Nbr6123.Edition2023, _ => 1.0, 45);
        Assert.Equal(0.21, Assert.Single(w45.Case.UniformLoads).Value, 1e-9);
        Assert.Empty(MemberWindLoads.IsolatedBars("V", [bar], Nbr6123.Edition2023, _ => 1.0, 90).Case.UniformLoads);
        // ℓ/c = 25 sem extremos obstruídos: K = 0,81 + 0,06·5/20 = 0,825 (Tabela 28).
        var k = MemberWindLoads.IsolatedBars("V", [bar], Nbr6123.Edition2023, _ => 1.0, 0, obstructedEnds: 0);
        Assert.Equal(0.825 * 0.42, Assert.Single(k.Case.UniformLoads).Value, 1e-9);
    }

    /// <summary>
    /// Pilar de seção retangular com vento a 45° em planta: a seção (c = 0,20 ao longo de −X, 0,10 ao longo de Y) vê o
    /// vento a 45° da direção X da figura, Cx = 1,4 e Cy = 0,7 (Tabela 26, retângulo). Fx da figura vai em +Y e Fy em +X:
    /// F = (0,7·0,20; 1,4·0,20) = (0,14; 0,28) kN/m, fora da direção do vento.
    /// </summary>
    [Fact]
    public void Pilar_retangular_com_vento_obliquo_tem_forca_lateral()
    {
        var w = MemberWindLoads.IsolatedBars("V", [Bar(1, 0, 0, 0, 0, 0, 4)], Nbr6123.Edition2023, _ => 1.0, 45);
        Assert.Equal(0.14, w.Case.UniformLoads.Single(l => l.Direction == LoadDirection.GlobalX).Value, 1e-9);
        Assert.Equal(0.28, w.Case.UniformLoads.Single(l => l.Direction == LoadDirection.GlobalY).Value, 1e-9);
    }

    /// <summary>
    /// Pilar W 200 × 15,0 em pé com vento em X, contra a face da mesa: α = 90° na figura do I, c = d = 0,20 m e bf/d =
    /// 0,5, entre as colunas de mesas 0,48c (Cy = 0,9) e c (Cy = 1,9): Cy = 0,9 + 1,0·0,02/0,52 = 0,9385;
    /// F = 0,9385·0,20 = 0,1877 kN/m.
    /// </summary>
    [Fact]
    public void Pilar_I_de_catalogo_pela_Tabela_26()
    {
        var w200 = ProfileCatalogs.Gerdau.TryFind("W 200 x 15,0", out var p) ? p.ToCoreSection() : throw new InvalidOperationException();
        var w = MemberWindLoads.IsolatedBars("V", [Bar(1, 0, 0, 0, 0, 0, 4, w200)], Nbr6123.Edition2023, _ => 1.0, 0);
        var l = Assert.Single(w.Case.UniformLoads);
        Assert.Equal(LoadDirection.GlobalX, l.Direction);
        Assert.Equal(0.1877, l.Value, 1e-3);
    }

    // Pórtico de galpão no plano x = cte: pilares de 6 m em y = 0 e 20, cumeeira a 7 m em y = 10.
    private static IEnumerable<Member> Frame(int first, double x) =>
    [
        Bar(first, x, 0, 0, x, 0, 6, Square), Bar(first + 1, x, 20, 0, x, 20, 6, Square),
        Bar(first + 2, x, 0, 6, x, 10, 7, Square), Bar(first + 3, x, 10, 7, x, 20, 6, Square),
    ];

    /// <summary>
    /// Galpão em montagem, sem fechamento: três pórticos a cada 5 m, barras de 0,10 m. Vento ao longo do galpão (0°):
    /// reticulados paralelos. Ae = 0,1·(12 + 2√101) = 3,2100 m², contorno 20·6 + 20·1/2 = 130 m², φ = 0,0247;
    /// Figura 12: Ca = 2,0 − 0,0247 = 1,9753; η = 1 (com φ tão baixo a Figura 14 passa de 1). F = 1,9753·3,21 = 6,341 kN
    /// por pórtico. Vento transversal (90°): barras isoladas; cada pilar (quadrado, α = 0°, Cx = 2,0) leva
    /// 2,0·0,10 = 0,20 kN/m em Y, 1,2 kN por pilar.
    /// </summary>
    [Fact]
    public void Galpao_em_montagem_sem_fechamento()
    {
        var bars = Frame(1, 0).Concat(Frame(11, 5)).Concat(Frame(21, 10)).ToList();
        var along = MemberWindLoads.PlaneLattices("V0", bars, Nbr6123.Edition2023, _ => 1.0, 0);
        var ae = 0.1 * (12 + 2 * Math.Sqrt(101));
        foreach (var first in new[] { 1, 11, 21 })
            Assert.Equal(1.9753 * ae, along.Case.UniformLoads.Where(l => l.Member.Id >= first && l.Member.Id < first + 4).Sum(l => l.Value * l.Member.Length), 1e-3);
        var across = MemberWindLoads.IsolatedBars("V90", bars, Nbr6123.Edition2023, _ => 1.0, 90);
        var columns = across.Case.UniformLoads.Where(l => l.Member.Id % 10 is 1 or 2).ToList();
        Assert.All(columns, l => { Assert.Equal(LoadDirection.GlobalY, l.Direction); Assert.Equal(0.20, l.Value, 1e-9); });
        Assert.Equal(6, columns.Count);
    }

    // Módulos das forças por metro num pilar vertical do perfil, q = 1, com o vento nas direções dadas, em ordem crescente.
    private static (double[] Forces, MemberWindCase Last) Around(CatalogProfile profile, params double[] directions)
    {
        var bar = Bar(1, 0, 0, 0, 0, 0, 4, profile.ToCoreSection());
        MemberWindCase w = null!;
        var forces = directions.Select(d =>
        {
            w = MemberWindLoads.IsolatedBars("V", [bar], Nbr6123.Edition2023, _ => 1.0, d);
            var fx = w.Case.UniformLoads.Where(l => l.Direction == LoadDirection.GlobalX).Sum(l => l.Value);
            var fy = w.Case.UniformLoads.Where(l => l.Direction == LoadDirection.GlobalY).Sum(l => l.Value);
            return Math.Sqrt(fx * fx + fy * fy);
        }).Order().ToArray();
        return (forces, w);
    }

    /// <summary>
    /// Cantoneira de abas iguais (Tabela 26, vértice a sotavento), abas c ao longo de X e Y: os ventos nas bissetrizes dão
    /// α = 0° (entra no lado côncavo: Cx = Cy = 1,8, |F| = 1,8·√2·c = 2,546c), α = 180° (−1,4 e −1,4: 1,980c) e α = 90°
    /// dos dois lados (−1,9 e −1,0: √(1,9² + 1,0²)·c = 2,147c).
    /// </summary>
    [Fact]
    public void Cantoneira_de_abas_iguais_pela_Tabela_26()
    {
        var angle = ProfileCatalogs.All.SelectMany(c => c.Profiles)
            .First(p => p.Shape == ProfileShape.ColdFormedAngle && p.Dimensions.TryGetValue("a", out var a) && p.Dimensions.TryGetValue("b", out var b) && a == b);
        var bounds = angle.ToCoreSection().Bounds!;
        var c = bounds.YMax - bounds.YMin;
        var (f, w) = Around(angle, 45, 135, 225, 315);
        Assert.All(new[] { 1.980, 2.147, 2.147, 2.546 }.Zip(f), p => Assert.Equal(p.First * c, p.Second, 2e-3 * c));
        Assert.Empty(w.Warnings);
    }

    /// <summary>
    /// T laminado de mesa igual à altura (T 19,05 × 2,50, c = bf = 19,05 mm, alma 19,05 mm, menor que 1,1c): pilar com vento nos
    /// eixos dá α = 0° (vento na mesa: Cx = 2,0, |F| = 2,0c), α = 180° (na ponta da alma: −1,7 e 2,1, 2,702c) e α = 90°
    /// (−1,6 e 2,15: 2,680c).
    /// </summary>
    [Fact]
    public void Perfil_T_pela_Tabela_26()
    {
        var tee = ProfileCatalogs.All.SelectMany(c => c.Profiles).First(p => p.Designation == "T 19,05 x 2,50");
        var (f, _) = Around(tee, 0, 90, 180, 270);
        Assert.All(new[] { 2.0, 2.680, 2.680, 2.702 }.Zip(f), p => Assert.Equal(p.First * 0.01905, p.Second, 1e-4));
    }

    /// <summary>Z formado a frio não está na Tabela 26: Ca = 2,1 na largura projetada, na direção do vento, com aviso.</summary>
    [Fact]
    public void Forma_fora_da_Tabela_26_usa_valor_a_favor_da_seguranca()
    {
        var z = ProfileCatalogs.All.SelectMany(c => c.Profiles).First(p => p.Shape == ProfileShape.ColdFormedLippedZ);
        var b = z.ToCoreSection().Bounds!;
        // pilar vertical: z local = −X, então o vento em X vê a largura em y local.
        var (f, w) = Around(z, 0);
        Assert.Equal(2.1 * (b.YMax - b.YMin), f[0], 1e-9);
        Assert.Contains(w.Warnings, t => t.Contains("não está na Tabela 26"));
    }

    /// <summary>Seção sem retângulo envolvente nem referência (arquivo antigo), com o nome do perfil: as cotas vêm do catálogo.</summary>
    [Fact]
    public void Secao_sem_cotas_usa_o_catalogo_pelo_nome()
    {
        var bare = Section.Plane("W 200 x 15,0", 1.9e-3, 1.3e-5);
        var w = MemberWindLoads.IsolatedBars("V", [Bar(1, 0, 0, 0, 0, 0, 4, bare)], Nbr6123.Edition2023, _ => 1.0, 0);
        Assert.Equal(0.1877, Assert.Single(w.Case.UniformLoads).Value, 1e-3);
        Assert.NotNull(MemberWindLoads.ShadowWidth(Bar(1, 0, 0, 0, 0, 0, 4, bare), new Vector3(1, 0, 0)));
    }

    /// <summary>
    /// Torre triangular de lado 2 m e 4 m de altura, como a quadrada (face x = 0 de barlavento, vento contra ela): Ae =
    /// 1,9657 m², φ = 0,2457; Figura 15 (triangular): Ca = 2,9 − 0,9·0,1457/0,3 = 2,4629, Fa = 4,841 kN com q = 1.
    /// Tabela 30, vento contra a face: a face I leva 0,57·Fa em n; as outras duas, 0,11 em n e 0,19 em t, somam em X
    /// 2·(0,11·sen 30° + 0,19·cos 30°) = 0,439: resultante 1,009·Fa em X.
    /// </summary>
    [Fact]
    public void Torre_triangular_pela_Tabela_30()
    {
        var corners = new[] { (0.0, -1.0), (0.0, 1.0), (Math.Sqrt(3), 0.0) };
        var list = new List<Member>();
        var id = 1;
        for (var k = 0; k < 3; k++)
        {
            var (x0, y0) = corners[k];
            var (x1, y1) = corners[(k + 1) % 3];
            list.Add(Bar(id++, x0, y0, 0, x0, y0, 4, Square));
            foreach (var z in new[] { 0.0, 2, 4 }) list.Add(Bar(id++, x0, y0, z, x1, y1, z, Square));
            list.Add(Bar(id++, x0, y0, 0, x1, y1, 2, Square));
            list.Add(Bar(id++, x1, y1, 2, x0, y0, 4, Square));
        }
        var w = MemberWindLoads.Tower("V", list, Nbr6123.Edition2023, TowerSection.Triangle, _ => 1.0, 0, faceDirection: 180);
        var fa = 2.4629 * 0.1 * (14 + 4 * Math.Sqrt(2));
        var fx = w.Case.UniformLoads.Where(l => l.Direction == LoadDirection.GlobalX).Sum(l => l.Value * l.Member.Length);
        var fy = w.Case.UniformLoads.Where(l => l.Direction == LoadDirection.GlobalY).Sum(l => l.Value * l.Member.Length);
        Assert.Equal(1.009 * fa, fx, 5e-3);
        Assert.Equal(0, fy, 1e-9);
        // Horizontais e diagonais da face I (os montantes são de duas faces): 0,57·Fa na fração 1,1657/1,9657 da sombra.
        var face1 = w.Case.UniformLoads.Where(l => l.Member.Start.X == 0 && l.Member.End.X == 0 && l.Member.Start.Z != l.Member.End.Z - 4 && l.Direction == LoadDirection.GlobalX)
            .Sum(l => l.Value * l.Member.Length);
        Assert.Equal(0.57 * fa * (6 + 4 * Math.Sqrt(2)) / (14 + 4 * Math.Sqrt(2)), face1, 3e-3);
    }

    /// <summary>
    /// Tubo Ø 88,9 cadastrado pelo usuário: a mesma carga do tubo igual do catálogo (seção circular, 8.2), e não a do
    /// quadrado que envolve o tubo.
    /// </summary>
    [Fact]
    public void Tubo_do_usuario_leva_o_coeficiente_de_secao_circular()
    {
        var (catalog, tube) = ProfileCatalogs.All.SelectMany(c => c.Profiles.Select(p => (c, p)))
            .First(x => x.p.Shape == ProfileShape.CircularTube && Math.Abs(x.p.Dimensions["d"] - 88.9) < 0.2);
        var embedded = tube.ToCoreSection();
        // O catálogo do usuário traz o mesmo perfil com outro nome de catálogo.
        var (before, user) = (ProfileCatalogs.User, new CatalogReference("Usuário (teste do vento)", tube.Designation));
        double Load(Section s) => Assert.Single(MemberWindLoads.IsolatedBars("V", [Bar(1, 0, 0, 0, 0, 0, 4, s)], Nbr6123.Edition2023, _ => 0.5, 0).Case.UniformLoads).Value;
        try
        {
            ProfileCatalogs.User = ProfileCatalog.Load(new MemoryStream(System.Text.Encoding.UTF8.GetBytes($$"""
                { "fabricante": "Usuário", "catalogo": "{{user.Catalog}}", "unidade": "mm", "familias": [
                  { "familia": "Tubos", "formato": "tubo-circular", "fabricacao": "laminado", "cotas": ["d", "t"],
                    "perfis": [["{{tube.Designation}}", {{tube.Dimensions["d"].ToString(System.Globalization.CultureInfo.InvariantCulture)}}, {{tube.Dimensions["t"].ToString(System.Globalization.CultureInfo.InvariantCulture)}}]] }] }
                """)));
            Assert.Equal(Load(embedded), Load(embedded with { Profile = user }), 1e-9);
        }
        finally
        {
            ProfileCatalogs.User = before;
        }
    }

    /// <summary>
    /// Acréscimo de diâmetro só para o vento (cordão de luzes de 15 mm, como no memorial da árvore de Natal): tubo
    /// Ø 48,3 ao longo de Y, vento em X, q = 0,6 kN/m² (Re = 70 000·31,3·0,0633 ≈ 1,4·10⁵, subcrítico, Ca = 1,2 da
    /// Tabela 27): F = 1,2·0,6·(0,0483 + 0,015) = 0,045576 kN/m, contra 0,034776 sem o cordão. Na barra retangular
    /// 0,10 × 0,20 da Tabela 26 (Cx 2,1, c 0,20) com 0,05 a mais: 2,1·1·0,25 = 0,525 kN/m.
    /// </summary>
    [Fact]
    public void Acrescimo_de_largura_so_para_o_vento()
    {
        var tube = ProfileCatalogs.All.SelectMany(c => c.Profiles)
            .First(p => p.Shape == ProfileShape.CircularTube && Math.Abs(p.Dimensions["d"] - 48.3) < 0.05).ToCoreSection();
        var bar = Bar(7, 0, 0, 0, 0, 4, 0, tube);
        double Load(Member m, double q, IReadOnlyDictionary<int, double>? e) =>
            Assert.Single(MemberWindLoads.IsolatedBars("V", [m], Nbr6123.Edition2023, _ => q, 0, extraWidth: e).Case.UniformLoads).Value;
        Assert.Equal(1.2 * 0.6 * 0.0483, Load(bar, 0.6, null), 1e-6);
        Assert.Equal(1.2 * 0.6 * 0.0633, Load(bar, 0.6, new Dictionary<int, double> { [7] = 0.015 }), 1e-6);
        Assert.Equal(1.2 * 0.6 * 0.0483, Load(bar, 0.6, new Dictionary<int, double> { [8] = 0.015 }), 1e-6);
        Assert.Equal(0.525, Load(Bar(1, 0, 0, 0, 0, 5, 0), 1.0, new Dictionary<int, double> { [1] = 0.05 }), 1e-9);
    }
}
