using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Casos de borda do gerador conferidos à mão pela ABNT NBR 6123:2023: V0 = 30 m/s, S1 = 1, categoria III, S3 = 1
/// (grupo 3, Tabela 4), S2 = b·Fr·(z/10)^p (5.3.3, Tabelas 1 e 2) e q = 0,613·Vk² (4.2).
/// </summary>
public class WindEdgeCaseTests
{
    private static Vector3 P(double x, double y, double z) => new(x, y, z);

    private static double Load(WindCase c, int panel) => c.Case.PanelLoads.Single(l => l.Panel == panel).Value;

    /// <summary>
    /// Platibanda de 1 m em volta de um prisma de 40 × 20 × 6 m com cobertura plana. A platibanda não tem ar interno
    /// atrás: em vez de Ce − Cpi, recebe a força de muro de 7.1 (Tabela 23, no solo, ℓ/ha = 40: Cf = 1,2) com q no topo
    /// (7 m; classe B, S2 = 0,94·0,98·0,7^0,105 = 0,8873, q = 0,4344 kN/m²), no sentido do vento, a de barlavento e a de
    /// sotavento. A altura h das Tabelas 6 e 7 continua a da parede (6 m), e as paredes não mudam com a platibanda.
    /// </summary>
    [Fact]
    public void Platibanda_recebe_forca_de_muro_sem_Cpi()
    {
        StructuralModel Box(bool parapet)
        {
            var m = new StructuralModel();
            m.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(40, 0, 0), P(40, 0, 6), P(0, 0, 6)]));
            m.SetLoadPanel(new LoadPanel(2, [P(0, 20, 0), P(0, 20, 6), P(40, 20, 6), P(40, 20, 0)]));
            m.SetLoadPanel(new LoadPanel(3, [P(0, 0, 0), P(0, 0, 6), P(0, 20, 6), P(0, 20, 0)]));
            m.SetLoadPanel(new LoadPanel(4, [P(40, 0, 0), P(40, 20, 0), P(40, 20, 6), P(40, 0, 6)]));
            m.SetLoadPanel(new LoadPanel(5, [P(0, 0, 6), P(40, 0, 6), P(40, 20, 6), P(0, 20, 6)]));
            if (!parapet) return m;
            m.SetLoadPanel(new LoadPanel(6, [P(0, 0, 6), P(40, 0, 6), P(40, 0, 7), P(0, 0, 7)]));      // normal −Y
            m.SetLoadPanel(new LoadPanel(7, [P(0, 20, 6), P(0, 20, 7), P(40, 20, 7), P(40, 20, 6)]));  // normal +Y
            m.SetLoadPanel(new LoadPanel(8, [P(0, 0, 6), P(0, 0, 7), P(0, 20, 7), P(0, 20, 6)]));      // paralela ao vento
            return m;
        }

        WindCase Run(StructuralModel m) =>
            WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, BuildingClass.B, 3, [-0.3], directions: [90]).Cases.Single();

        var with = Run(Box(true));
        var without = Run(Box(false));
        var q7 = 0.613 * Math.Pow(30 * 0.94 * 0.98 * Math.Pow(0.7, 0.105), 2) / 1000;
        Assert.Equal(0.4344, q7, 4);
        // Pontas (EN 1991-1-4:2005, 7.4.1, Tabela 7.9, φ = 1, h = 1 m): em x = 0 a platibanda 8 faz canto de retorno
        // (2,1 até 0,3 m, 1,8 até 2 m, 1,4 até 4 m); em x = 40, ponta livre com ℓ/h = 40 (3,4, 2,1 e 1,7); 1,2 no resto.
        // Média: (0,3·2,1 + 1,7·1,8 + 2·1,4 + 0,3·3,4 + 1,7·2,1 + 2·1,7 + 32·1,2)/40 = 1,322 = 1,2·1,10167.
        var mean = (0.3 * 2.1 + 1.7 * 1.8 + 2 * 1.4 + 0.3 * 3.4 + 1.7 * 2.1 + 2 * 1.7 + 32 * 1.2) / 40;
        Assert.Equal(-mean * q7, Load(with, 6), 4);   // força +Y = −valor na normal −Y
        Assert.Equal(mean * q7, Load(with, 7), 4);
        var bands = with.Case.PanelLoads.Single(l => l.Panel == 6).Bands!;
        Assert.Equal(-2.1 * q7, bands.At(0.1 * Math.Sign(bands.Axis.X)), 4);
        Assert.Equal(-1.2 * q7, bands.At(20 * Math.Sign(bands.Axis.X)), 4);
        Assert.Equal(-3.4 * q7, bands.At(39.9 * Math.Sign(bands.Axis.X)), 4);
        Assert.DoesNotContain(with.Case.PanelLoads, l => l.Panel == 8);
        foreach (var panel in new[] { 1, 2, 3, 4 })
            Assert.Equal(Load(without, panel), Load(with, panel), 9);
    }

    /// <summary>
    /// Uma água com pé-direito desigual: planta 20 × 10 m, parede baixa de 4 m em y = 10 e alta de 4 + 10·tg 10° =
    /// 5,763 m em y = 0, telhado em duas metades ao longo da inclinação. Classe A (20 m), q no topo com
    /// S2 = 0,94·1,00·0,5763^0,10 = 0,8896: q = 0,4366 kN/m². Tabela 8, θ = 10°: vento a 90° vindo do lado alto,
    /// H e I (metade alta) −1,0 e L e J −0,5; a −90°, vindo do lado baixo, H e I −0,4 e L e J −1,0. Cpi = 0.
    /// </summary>
    [Fact]
    public void Uma_agua_com_pe_direito_desigual()
    {
        var hi = 4 + 10 * Math.Tan(10 * Math.PI / 180);
        var mid = (hi + 4) / 2;
        var m = new StructuralModel();
        m.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(20, 0, 0), P(20, 0, hi), P(0, 0, hi)]));
        m.SetLoadPanel(new LoadPanel(2, [P(0, 10, 0), P(0, 10, 4), P(20, 10, 4), P(20, 10, 0)]));
        m.SetLoadPanel(new LoadPanel(3, [P(0, 0, 0), P(0, 0, hi), P(0, 10, 4), P(0, 10, 0)]));
        m.SetLoadPanel(new LoadPanel(4, [P(20, 0, 0), P(20, 10, 0), P(20, 10, 4), P(20, 0, hi)]));
        m.SetLoadPanel(new LoadPanel(5, [P(0, 0, hi), P(20, 0, hi), P(20, 5, mid), P(0, 5, mid)]));   // metade alta (H e I)
        m.SetLoadPanel(new LoadPanel(6, [P(0, 5, mid), P(20, 5, mid), P(20, 10, 4), P(0, 10, 4)]));   // metade baixa (L e J)
        var g = WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, [0], directions: [90, 270]);
        var q = 0.613 * Math.Pow(30 * 0.94 * Math.Pow(hi / 10, 0.10), 2) / 1000;
        Assert.Equal(0.4366, q, 4);

        // Sucção (positiva para fora, e a normal destes panos aponta para cima).
        var fromHigh = g.Cases.Single(c => c.Direction == 90);
        var fromLow = g.Cases.Single(c => c.Direction == 270);
        Assert.Equal(1.0 * q, Load(fromHigh, 5), 4);
        Assert.Equal(0.5 * q, Load(fromHigh, 6), 4);
        Assert.Equal(0.4 * q, Load(fromLow, 5), 4);
        Assert.Equal(1.0 * q, Load(fromLow, 6), 4);
    }

    /// <summary>
    /// Abertura dominante (6.3.2.2) num trecho de 10 m da fachada longa y = 0 de um prisma de 40 × 20 × 6 m, cobertura
    /// plana, com área 3 vezes a soma das outras aberturas. O Cpi muda com o vento: a 90° a abertura está a barlavento,
    /// Cpi = +0,6 pela razão 3; a 270° está a sotavento, Cpi = Ce da face (B, h/b = 0,3, a/b = 2: −0,5); a 0° está numa
    /// face paralela, a menos de x = max(20/3; 40/4) = 10 m da borda de barlavento (A1, alta sucção), Cpi = −0,9 pela
    /// outra tabela de razões; a 180° está a 30 m da borda, na faixa A3 (Nota 3, a/b = 2: −0,2), Cpi = −0,2.
    /// </summary>
    [Fact]
    public void Abertura_dominante_muda_o_Cpi_com_a_direcao()
    {
        var m = new StructuralModel();
        m.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(10, 0, 0), P(10, 0, 6), P(0, 0, 6)]));    // abertura
        m.SetLoadPanel(new LoadPanel(2, [P(10, 0, 0), P(40, 0, 0), P(40, 0, 6), P(10, 0, 6)]));
        m.SetLoadPanel(new LoadPanel(3, [P(0, 20, 0), P(0, 20, 6), P(40, 20, 6), P(40, 20, 0)]));
        m.SetLoadPanel(new LoadPanel(4, [P(0, 0, 0), P(0, 0, 6), P(0, 20, 6), P(0, 20, 0)]));
        m.SetLoadPanel(new LoadPanel(5, [P(40, 0, 0), P(40, 20, 0), P(40, 20, 6), P(40, 0, 6)]));
        m.SetLoadPanel(new LoadPanel(6, [P(0, 0, 6), P(40, 0, 6), P(40, 20, 6), P(0, 20, 6)]));
        var g = WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, BuildingClass.B, 3, [0],
            opening: new WindDominantOpening(1, 3));
        // Aberta, o Cpi da abertura; fechada, o Cpi informado (0): oito casos, o pior sai da combinação.
        Assert.Equal(8, g.Cases.Count);
        Assert.Equal(4, g.Cases.Count(c => c.Cpi == 0));
        double Open(double d) => g.Cases.Single(c => c.Direction == d && c.Cpi != 0).Cpi;
        Assert.Equal(0.6, Open(90), 9);
        Assert.Equal(-0.5, Open(270), 9);
        Assert.Equal(-0.9, Open(0), 9);
        Assert.Equal(-0.2, Open(180), 9);
        Assert.Throws<ArgumentException>(() => WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III,
            BuildingClass.B, 3, [0], opening: new WindDominantOpening(6, 3)));

        // Face praticamente aberta (razão ≥ 6) na faixa de alta sucção: Cpi −1,1 (ADR 0120, decisão 21), com aviso; a
        // barlavento e a sotavento nada muda além do que a tabela já dá.
        var open = WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, BuildingClass.B, 3, [0],
            opening: new WindDominantOpening(1, 6));
        Assert.Equal(-1.1, open.Cases.Single(c => c.Direction == 0 && c.Cpi != 0).Cpi, 9);
        Assert.Contains(open.Warnings, w => w.StartsWith("Vento a 0°: abertura dominante em zona de alta sucção com razão 6"));
        Assert.Equal(-0.2, open.Cases.Single(c => c.Direction == 180 && c.Cpi != 0).Cpi, 9);

        // Pelo arquivo (formato 36): a abertura gravada em WindSettings chega ao gerador.
        m.Wind = new WindSettings { V0 = 30, Category = "III", BuildingClass = "B", S3Group = 3, Cpi = [0], DominantOpening = new WindDominantOpening(1, 3) };
        Assert.Equal([0.6, 0], WindCaseGenerator.Generate(m).Cases.Where(c => c.Direction == 90).Select(c => c.Cpi));
    }

    /// <summary>
    /// Galpão de 40 × 20 m, beiral a 6 m, águas de 11,31° até 7,6 m e lanternim de y = 8 a 12 m (faces verticais de 0,6 m
    /// e telhado próprio até 8,6 m). Não é telhado múltiplo: as duas águas do mesmo lado vêm em seguida. Pela Tabela 7
    /// (h/b = 0,3, classe B, q no topo, 8,6 m: S2 = 0,94·0,98·0,86^0,105 = 0,9067, q = 0,4536 kN/m²): a 90°, EFI =
    /// −1,2 + (1,31/5)·0,2 = −1,1476 nas águas de barlavento e na face vertical de barlavento do lanternim (Ce da zona do
    /// telhado), GHJ = −0,4 nas de sotavento; a 0°, x = 10 m e média EG/FH/IJ = (10·0,8 + 10·0,6 + 20·0,2)/40 = 0,45 de
    /// sucção em cada água. Cpi = 0.
    /// </summary>
    [Fact]
    public void Lanternim_fica_com_o_Ce_da_zona_do_telhado()
    {
        var m = new StructuralModel();
        var id = 1;
        void S(params Vector3[] v) => m.SetLoadPanel(new LoadPanel(id++, v));
        S(P(0, 0, 0), P(40, 0, 0), P(40, 0, 6), P(0, 0, 6));
        S(P(0, 20, 0), P(0, 20, 6), P(40, 20, 6), P(40, 20, 0));
        S(P(0, 0, 0), P(0, 0, 6), P(0, 8, 7.6), P(0, 8, 8.2), P(0, 10, 8.6), P(0, 12, 8.2), P(0, 12, 7.6), P(0, 20, 6), P(0, 20, 0));
        S(P(40, 0, 0), P(40, 20, 0), P(40, 20, 6), P(40, 12, 7.6), P(40, 12, 8.2), P(40, 10, 8.6), P(40, 8, 8.2), P(40, 8, 7.6), P(40, 0, 6));
        S(P(0, 0, 6), P(40, 0, 6), P(40, 8, 7.6), P(0, 8, 7.6));          // 5: água de barlavento a 90°
        S(P(0, 12, 7.6), P(40, 12, 7.6), P(40, 20, 6), P(0, 20, 6));      // 6
        S(P(0, 8, 7.6), P(40, 8, 7.6), P(40, 8, 8.2), P(0, 8, 8.2));      // 7: face do lanternim, normal −Y
        S(P(0, 12, 7.6), P(0, 12, 8.2), P(40, 12, 8.2), P(40, 12, 7.6));  // 8: normal +Y
        S(P(0, 8, 8.2), P(40, 8, 8.2), P(40, 10, 8.6), P(0, 10, 8.6));    // 9
        S(P(0, 10, 8.6), P(40, 10, 8.6), P(40, 12, 8.2), P(0, 12, 8.2));  // 10
        var g = WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, BuildingClass.B, 3, [0], directions: [90, 0]);
        var q = 0.613 * Math.Pow(30 * 0.94 * 0.98 * Math.Pow(0.86, 0.105), 2) / 1000;
        Assert.Equal(0.4536, q, 4);
        Assert.DoesNotContain(g.Warnings, w => w.StartsWith("Telhado múltiplo"));
        Assert.Contains(g.Warnings, w => w.StartsWith("Lanternim"));
        var across = g.Cases.Single(c => c.Direction == 90);
        foreach (var panel in new[] { 5, 9 }) Assert.Equal(1.1476 * q, Load(across, panel), 4);
        foreach (var panel in new[] { 6, 10 }) Assert.Equal(0.4 * q, Load(across, panel), 4);
        Assert.Equal(1.1476 * q, Load(across, 7), 4);   // sucção para −Y, na normal do pano
        Assert.Equal(0.4 * q, Load(across, 8), 4);
        var along = g.Cases.Single(c => c.Direction == 0);
        foreach (var panel in new[] { 5, 6, 9, 10 }) Assert.Equal(0.45 * q, Load(along, panel), 4);
    }

    /// <summary>
    /// Cobertura isolada de duas águas (Tabela 25), 20 × 10 m, a 5 m do chão, θ = 10° (tg θ = 0,1763), classe A, q no
    /// topo (5,88 m): S2 = 0,94·0,5882^0,10 = 0,8914, q = 0,4384 kN/m². Carregamento 1: barlavento 2,4·tg θ + 0,6 =
    /// 1,023 e sotavento 3,0·tg θ − 0,5 = 0,029, para baixo; carregamento 2: 0,6·tg θ − 0,74 = −0,634 e −1,0, para cima.
    /// Vento paralelo à geratriz: atrito Ft = 0,5·q·a·b (7.2.2, como impresso na de 2023).
    /// </summary>
    [Fact]
    public void Cobertura_isolada_de_duas_aguas()
    {
        var t = Math.Tan(10 * Math.PI / 180);
        var m = new StructuralModel();
        m.SetLoadPanel(new LoadPanel(1, [P(0, 0, 5), P(20, 0, 5), P(20, 5, 5 + 5 * t), P(0, 5, 5 + 5 * t)]));
        m.SetLoadPanel(new LoadPanel(2, [P(0, 5, 5 + 5 * t), P(20, 5, 5 + 5 * t), P(20, 10, 5), P(0, 10, 5)]));
        m.AddNode(1, 0, 0, 0);
        var g = WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, [0], directions: [90, 0]);
        var q = 0.613 * Math.Pow(30 * 0.94 * Math.Pow((5 + 5 * t) / 10, 0.10), 2) / 1000;
        Assert.Equal(0.4384, q, 4);
        var (one, two) = (g.Cases[0], g.Cases[1]);
        Assert.Equal(-(2.4 * t + 0.6) * q, Load(one, 1), 4);   // valor na normal, que aponta para cima
        Assert.Equal(-(3.0 * t - 0.5) * q, Load(one, 2), 4);
        Assert.Equal(-(0.6 * t - 0.74) * q, Load(two, 1), 4);
        Assert.Equal(1.0 * q, Load(two, 2), 4);
        var friction = g.Cases.Single(c => c.Direction == 0).Case.PanelLoads;
        var area = 20 * 5 / Math.Cos(10 * Math.PI / 180);
        Assert.Equal(0.5 * q * 20 * 10, friction.Sum(l => l.Value * area), 3);
    }

    /// <summary>
    /// Edifício de 30 × 20 × 60 m: pela Tabela 31, a estrutura de aço soldada tem T1 = 0,29·√60 − 0,4 = 1,85 s &gt; 1 s, e
    /// o gerador avisa que vale o vento dinâmico (9.1). Com 12 m, nenhum tipo passa de 1 s.
    /// </summary>
    [Fact]
    public void Edificio_alto_avisa_o_vento_dinamico()
    {
        StructuralModel Tower(double h)
        {
            var m = new StructuralModel();
            m.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(30, 0, 0), P(30, 0, h), P(0, 0, h)]));
            m.SetLoadPanel(new LoadPanel(2, [P(0, 20, 0), P(0, 20, h), P(30, 20, h), P(30, 20, 0)]));
            m.SetLoadPanel(new LoadPanel(3, [P(0, 0, 0), P(0, 0, h), P(0, 20, h), P(0, 20, 0)]));
            m.SetLoadPanel(new LoadPanel(4, [P(30, 0, 0), P(30, 20, 0), P(30, 20, h), P(30, 0, h)]));
            m.SetLoadPanel(new LoadPanel(5, [P(0, 0, h), P(30, 0, h), P(30, 20, h), P(0, 20, h)]));
            return m;
        }

        IReadOnlyList<string> Warnings(double h) =>
            WindCaseGenerator.Generate(Tower(h), Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, [0], directions: [90]).Warnings;
        Assert.Contains(Warnings(60), w => w.StartsWith("Altura de 60 m") && w.Contains("aço soldada"));
        Assert.DoesNotContain(Warnings(12), w => w.StartsWith("Altura de"));

        // Com 24 m, só o aço soldado passa (0,29·√24 − 0,4 = 1,02 s); concreto aporticado dá 0,05 + 0,015·24 = 0,41 s.
        // O tipo sai do material das barras: prédio de concreto não recebe o aviso do aço (achado da frente Testes).
        IReadOnlyList<string> With(MaterialKind kind)
        {
            var m = Tower(24);
            m.AddMember(new Member(1, m.AddNode(1, 0, 0, 0), m.AddNode(2, 0, 0, 24), Section.Plane("pilar", 0.1, 1e-3), new Material("m", 2e7, 25, 1e7) { Kind = kind }));
            return WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, [0], directions: [90]).Warnings;
        }
        Assert.DoesNotContain(With(MaterialKind.CastInPlaceConcrete), w => w.StartsWith("Altura de"));
        Assert.Contains(With(MaterialKind.Steel), w => w.StartsWith("Altura de 24 m") && w.Contains("aço soldada"));
    }

    /// <summary>
    /// Cumeeira paralela ao lado menor (planta 20 × 30 m, cumeeira de 20 m ao longo de X, vão de 30 m, beiral a 6 m,
    /// θ = 10°), que a Tabela 7 não cobre: o gerador aplica a tabela com as zonas pelo vão e pela cumeeira e avisa.
    /// Na mão, h/b = 6/20 = 0,3 (linha h/b ≤ 1/2, θ = 10°): EFI −1,2, GHJ −0,4, EG −0,8, FH −0,6; Nota 3 com a/b = 1,5:
    /// IJ = −0,4. Vento a 0° (ao longo da cumeeira): x = min(máx(30/3; 20/4); 2·6) = 10 m de EG e o resto (a/2 = 10 m)
    /// em IJ, que com a cumeeira curta leva o Ce da EG (túnel virtual: −0,57 contra −0,4 da tabela); média −0,8 em cada água. Vento a 90°: água de barlavento −1,2 e de sotavento −0,4.
    /// </summary>
    [Fact]
    public void Cumeeira_paralela_ao_lado_menor_usa_a_Tabela_7_pelo_vao()
    {
        var zr = 6 + 15 * Math.Tan(10 * Math.PI / 180);
        var m = new StructuralModel();
        m.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(20, 0, 0), P(20, 0, 6), P(0, 0, 6)]));
        m.SetLoadPanel(new LoadPanel(2, [P(0, 30, 0), P(0, 30, 6), P(20, 30, 6), P(20, 30, 0)]));
        m.SetLoadPanel(new LoadPanel(3, [P(0, 0, 0), P(0, 0, 6), P(0, 15, zr), P(0, 30, 6), P(0, 30, 0)]));
        m.SetLoadPanel(new LoadPanel(4, [P(20, 0, 0), P(20, 30, 0), P(20, 30, 6), P(20, 15, zr), P(20, 0, 6)]));
        m.SetLoadPanel(new LoadPanel(5, [P(0, 0, 6), P(20, 0, 6), P(20, 15, zr), P(0, 15, zr)]));   // água voltada para −Y
        m.SetLoadPanel(new LoadPanel(6, [P(0, 15, zr), P(20, 15, zr), P(20, 30, 6), P(0, 30, 6)])); // água voltada para +Y
        var g = WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, BuildingClass.B, 3, [0], [0, 90]);
        var q = g.DynamicPressure;
        Assert.Contains(g.Warnings, w => w.StartsWith("Telhado com a cumeeira paralela ao lado menor"));
        var at0 = g.Cases.Single(c => c.Direction == 0);
        Assert.Equal(0.8 * q, Math.Abs(Load(at0, 5)), 3);
        Assert.Equal(0.8 * q, Math.Abs(Load(at0, 6)), 3);
        var at90 = g.Cases.Single(c => c.Direction == 90);
        Assert.Equal(0.4 * q, Math.Abs(Load(at90, 6)), 3);
        Assert.Equal(1.2 * q, Math.Abs(Load(at90, 5)), 3);
    }

    /// <summary>
    /// Platibanda da mesma casa de 40 × 20 × 6 m dividida em 50 panos de 0,8 m × 1 m na face de barlavento. O ℓ da
    /// Tabela 23 é o da platibanda inteira (ℓ/ha = 40: Cf = 1,2), não o do pano (ℓ/ha = 0,8, fora da tabela): o meio recebe
    /// 1,2·q com q no topo (7 m, q = 0,4344 kN/m², conta do teste acima), e as pontas mais. Antes cada pano ficava sem vento.
    /// </summary>
    [Fact]
    public void Platibanda_em_panos_curtos_usa_o_comprimento_inteiro()
    {
        var m = new StructuralModel();
        m.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(40, 0, 0), P(40, 0, 6), P(0, 0, 6)]));
        m.SetLoadPanel(new LoadPanel(2, [P(0, 20, 0), P(0, 20, 6), P(40, 20, 6), P(40, 20, 0)]));
        m.SetLoadPanel(new LoadPanel(3, [P(0, 0, 0), P(0, 0, 6), P(0, 20, 6), P(0, 20, 0)]));
        m.SetLoadPanel(new LoadPanel(4, [P(40, 0, 0), P(40, 20, 0), P(40, 20, 6), P(40, 0, 6)]));
        m.SetLoadPanel(new LoadPanel(5, [P(0, 0, 6), P(40, 0, 6), P(40, 20, 6), P(0, 20, 6)]));
        for (var k = 0; k < 50; k++)
            m.SetLoadPanel(new LoadPanel(10 + k, [P(0.8 * k, 0, 6), P(0.8 * (k + 1), 0, 6), P(0.8 * (k + 1), 0, 7), P(0.8 * k, 0, 7)]));
        var g = WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, BuildingClass.B, 3, [-0.3], directions: [90]);
        var q7 = 0.613 * Math.Pow(30 * 0.94 * 0.98 * Math.Pow(0.7, 0.105), 2) / 1000;
        var c = g.Cases.Single();
        // Sem platibanda nas faces vizinhas, as duas pontas são livres (EN 1991-1-4:2005, Tabela 7.9, ℓ/h = 40): 3,4 até
        // 0,3 m, 2,1 até 2 m, 1,7 até 4 m e 1,2 no resto; cada pano leva a média no seu trecho.
        static double Cp(double d) => d < 0.3 ? 3.4 : d < 2 ? 2.1 : d < 4 ? 1.7 : 1.2;
        for (var k = 0; k < 50; k++)
        {
            var avg = Enumerable.Range(0, 8000).Average(i => { var x = 0.8 * k + (i + 0.5) * 0.8 / 8000; return Math.Max(Cp(x), Cp(40 - x)); });
            Assert.Equal(-avg * q7, Load(c, 10 + k), 3);
        }
        Assert.Equal(-1.2 * q7, Load(c, 35), 4);
        Assert.DoesNotContain(g.Warnings, w => w.Contains("sem vento"));
    }

    /// <summary>
    /// Caixa d'água de 4 × 2 × 3 m (x de 8 a 12, y de 4 a 6, z de 6 a 9) sobre a laje plana de uma casa de 20 × 10 × 6 m.
    /// A norma não cobre alturas diferentes; a caixa leva a Tabela 6 dela mesma (ADR 0120, decisão 25): h/b = 3/2 = 1,5 e
    /// a/b = 2, linha 1/2 &lt; h/b ≤ 3/2 e 2 ≤ a/b ≤ 4. Vento em +Y (α = 90°, na face de 4 m): A = +0,7, B = −0,6 e, nas
    /// faces de 2 m, C1/D1 = −0,9 até min(2h; b/2) = 1 m e C2/D2 = −0,5 no resto, média −0,7. Vento em +X (α = 0°): C = +0,7,
    /// D = −0,3 e, nas faces de 4 m, A1/B1 = −0,9 até x = min(max(b/3; a/4); 2h) = 1 m, A2/B2 = −0,4 até a/2 = 2 m e
    /// A3/B3 = −0,2 no resto (Nota 3, a/b ≥ 2), média (1·0,9 + 1·0,4 + 2·0,2)/4 = −0,425. q na cota (classe A, S3 = 1): média de 0,613·(30·0,94·(z/10)^0,10)² de 6 a 9 m ≈ 0,4598
    /// kN/m². Cpi = 0. Antes a caixa era lanternim: sucção da cobertura nas duas faces e força nula.
    /// </summary>
    [Fact]
    public void Caixa_dagua_sobre_a_laje_leva_a_Tabela_6_dela_mesma()
    {
        var m = new StructuralModel();
        var id = 1;
        void S(params Vector3[] v) => m.SetLoadPanel(new LoadPanel(id++, v));
        S(P(0, 0, 0), P(20, 0, 0), P(20, 0, 6), P(0, 0, 6));
        S(P(0, 10, 0), P(0, 10, 6), P(20, 10, 6), P(20, 10, 0));
        S(P(0, 0, 0), P(0, 0, 6), P(0, 10, 6), P(0, 10, 0));
        S(P(20, 0, 0), P(20, 10, 0), P(20, 10, 6), P(20, 0, 6));
        S(P(0, 0, 6), P(20, 0, 6), P(20, 10, 6), P(0, 10, 6));           // 5: laje
        S(P(8, 4, 6), P(12, 4, 6), P(12, 4, 9), P(8, 4, 9));             // 6: caixa, normal −Y
        S(P(8, 6, 6), P(8, 6, 9), P(12, 6, 9), P(12, 6, 6));             // 7: +Y
        S(P(8, 4, 6), P(8, 4, 9), P(8, 6, 9), P(8, 6, 6));               // 8: −X
        S(P(12, 4, 6), P(12, 6, 6), P(12, 6, 9), P(12, 4, 9));           // 9: +X
        var g = WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, BuildingClass.A, 3, [0], directions: [90, 0]);
        Assert.Contains(g.Warnings, w => w.StartsWith("Volume elevado de 4 × 2 m, 3 m acima"));
        Assert.DoesNotContain(g.Warnings, w => w.StartsWith("Lanternim") || w.StartsWith("Platibanda"));
        var qBar = Enumerable.Range(0, 300).Average(k => 0.613 * Math.Pow(30 * 0.94 * Math.Pow((6 + (k + 0.5) * 0.01) / 10, 0.10), 2) / 1000);
        Assert.Equal(0.4598, qBar, 3);
        var y = g.Cases.Single(c => c.Direction == 90);   // normais para fora: carga na normal = −Ce·q
        Assert.Equal(-0.7 * qBar, Load(y, 6), 3);
        Assert.Equal(0.6 * qBar, Load(y, 7), 3);
        Assert.Equal(0.7 * qBar, Load(y, 8), 3);
        Assert.Equal(0.7 * qBar, Load(y, 9), 3);
        var x = g.Cases.Single(c => c.Direction == 0);
        Assert.Equal(-0.7 * qBar, Load(x, 8), 3);
        Assert.Equal(0.3 * qBar, Load(x, 9), 3);
        Assert.Equal(0.425 * qBar, Load(x, 6), 3);
        Assert.Equal(0.425 * qBar, Load(x, 7), 3);
    }

    /// <summary>
    /// Sobrado de 20 × 10 m com um pano de parede por andar (0 a 3 m e 3 a 6 m), laje plana em 6 m e a laje do piso em 3 m
    /// também como pano, todos no vento. A laje do piso tem cobertura em cima: não é cobertura e não pega vento, e as paredes
    /// do 2º andar seguem a Tabela 6 (antes viravam platibanda, com a força de muro nas duas faces, e a laje do piso levava a
    /// sucção do telhado). As cargas têm de ser as mesmas do sobrado sem o pano do piso.
    /// </summary>
    [Fact]
    public void Laje_de_piso_no_vento_nao_vira_cobertura()
    {
        StructuralModel House(bool floor)
        {
            var m = new StructuralModel();
            var id = 1;
            void S(params Vector3[] v) => m.SetLoadPanel(new LoadPanel(id++, v));
            foreach (var (z0, z1) in new[] { (0.0, 3.0), (3.0, 6.0) })
            {
                S(P(0, 0, z0), P(20, 0, z0), P(20, 0, z1), P(0, 0, z1));
                S(P(0, 10, z0), P(0, 10, z1), P(20, 10, z1), P(20, 10, z0));
                S(P(0, 0, z0), P(0, 0, z1), P(0, 10, z1), P(0, 10, z0));
                S(P(20, 0, z0), P(20, 10, z0), P(20, 10, z1), P(20, 0, z1));
            }
            S(P(0, 0, 6), P(20, 0, 6), P(20, 10, 6), P(0, 10, 6));   // 9: cobertura
            if (floor) S(P(0, 0, 3), P(20, 0, 3), P(20, 10, 3), P(0, 10, 3));   // 10: piso
            return m;
        }
        WindGeneration Run(bool floor) => WindCaseGenerator.Generate(House(floor), Nbr6123.Edition2023, 30, 1, TerrainCategory.III, BuildingClass.A, 3, [0.2, -0.3], directions: [0, 90]);
        var with = Run(true);
        var without = Run(false);
        Assert.Contains(with.Warnings, w => w.StartsWith("Piso interno: 1 pano") && w.Contains("P10"));
        Assert.DoesNotContain(with.Warnings, w => w.StartsWith("Platibanda"));
        Assert.Equal(without.Cases.Count, with.Cases.Count);
        foreach (var (a, b) in with.Cases.Zip(without.Cases))
        {
            Assert.DoesNotContain(a.Case.PanelLoads, l => l.Panel == 10);
            for (var panel = 1; panel <= 9; panel++) Assert.Equal(Load(b, panel), Load(a, panel), 9);
        }
    }

    /// <summary>
    /// Casa de 20 × 10 × 6 m com as duas fachadas de 20 m (±Y) esquecidas: o vento a 90°, contra a face maior, só tinha as
    /// sucções das laterais e da laje, sem aviso. Agora o gerador acusa as fachadas; com elas lançadas, some. Com a fachada
    /// +Y lançada só até 3 m (um andar), acusa o topo abaixo da laje em 6 m.
    /// </summary>
    [Fact]
    public void Fachada_sem_pano_e_acusada()
    {
        WindGeneration Run(params Vector3[][] extra)
        {
            var m = new StructuralModel();
            var id = 1;
            foreach (var o in new[]
            {
                new[] { P(0, 0, 0), P(0, 0, 6), P(0, 10, 6), P(0, 10, 0) },
                new[] { P(20, 0, 0), P(20, 10, 0), P(20, 10, 6), P(20, 0, 6) },
                new[] { P(0, 0, 6), P(20, 0, 6), P(20, 10, 6), P(0, 10, 6) },
            }.Concat(extra))
                m.SetLoadPanel(new LoadPanel(id++, o));
            return WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, BuildingClass.A, 3, [0], directions: [0, 90]);
        }
        var front = new[] { P(0, 0, 0), P(20, 0, 0), P(20, 0, 6), P(0, 0, 6) };
        var back = new[] { P(0, 10, 0), P(0, 10, 6), P(20, 10, 6), P(20, 10, 0) };
        var missing = Run().Warnings.Where(w => w.StartsWith("Fachada")).ToList();
        Assert.Equal(2, missing.Count);
        Assert.Contains(missing, w => w.StartsWith("Fachada +Y sem pano de parede"));
        Assert.Contains(missing, w => w.StartsWith("Fachada −Y sem pano de parede"));
        Assert.DoesNotContain(Run(front, back).Warnings, w => w.StartsWith("Fachada"));
        var low = new[] { P(0, 10, 0), P(0, 10, 3), P(20, 10, 3), P(20, 10, 0) };
        Assert.Equal(["Fachada +Y com panos só até 3 m, abaixo da cobertura (6 m)"], Run(front, low).Warnings.Where(w => w.StartsWith("Fachada")).Select(w => w[..w.IndexOf(':')]));
    }
}
