using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Protensão por cargas equivalentes e cargas móveis, contra os exemplos de verificação do SAP2000 e do CSiBridge
/// (COMPUTERS AND STRUCTURES, "Analysis Verification Examples for SAP2000 and CSiBridge", 2016) e a estática.
/// </summary>
public class PrestressAndMovingLoadTests
{
    private readonly ITestOutputHelper _out;

    public PrestressAndMovingLoadTests(ITestOutputHelper output) => _out = output;

    /// <summary>
    /// SAP2000, Exemplo 1-009 (Prestress Applied to Frame Objects): viga biapoiada de 360 in, 18 in × 30 in
    /// (I = 40 500 in⁴, Av = 450 in², E = 3600 ksi, G = 1500 ksi), cabo parabólico com excentricidades de +10, −10 e
    /// +3 in, tracionado com 220 kip pela esquerda, μ = 0,15, k = 0,0001/in e 4,6 kip de perda por encurtamento
    /// elástico. Cálculo manual do exemplo (carga equivalente uniforme): flecha de 0,16564 in e momento de
    /// −2004,3 kip·in no meio. SAP2000 com a protensão por cargas: 0,17028 in e −2061,5 kip·in; com o cabo como
    /// elemento (trechos de 12 in): 0,16484 in e −2001,7 kip·in. O próprio manual aceita 3% entre os métodos.
    /// </summary>
    [Fact]
    public void SAP2000_1_009_protensao_por_cargas_equivalentes()
    {
        var mat = new Material("1-009", 3600, 0, 1500);
        var sec = Section.Plane("18x30", 540, 40500, 450);
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 180, 0);
        var c = model.AddPlaneNode(3, 360, 0);
        var left = model.AddMember(new Member(1, a, b, sec, mat));
        var right = model.AddMember(new Member(2, b, c, sec, mat));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(c));

        // O cabo passa pelas duas barras: o traçado de cada uma é a metade da parábola.
        double Drape(double x)
        {
            var t = x / 360;
            return 10 * 2 * (t - 0.5) * (t - 1) + 10 * 4 * t * (t - 1) + 3 * 2 * t * (t - 0.5);
        }

        const int segments = 30;
        var lc = new LoadCase("protensão");
        var profileLeft = Enumerable.Range(0, segments + 1).Select(i => (180.0 * i / segments, Drape(180.0 * i / segments))).ToArray();
        var forces = PrestressLoads.AddTo(lc, new PrestressTendon(left, 220, profileLeft)
        {
            CurvatureFriction = 0.15, Wobble = 0.0001, OtherLosses = 4.6,
        });
        // Segunda barra: continua com a força e o desvio acumulados no meio do vão.
        var profileRight = Enumerable.Range(0, segments + 1).Select(i => (180.0 * i / segments, Drape(180 + 180.0 * i / segments))).ToArray();
        var atMiddle = forces[^1] + 4.6;
        var forcesRight = PrestressLoads.AddTo(lc, new PrestressTendon(right, atMiddle, profileRight)
        {
            CurvatureFriction = 0.15, Wobble = 0.0001, OtherLosses = 4.6,
        });

        var r = LinearStaticAnalysis.Run(model, lc);

        _out.WriteLine($"Uz={r.Displacement(2).Uz} My={r.InternalForcesAt(1, 180).My} P0={forces[0]} PL={forcesRight[^1]}");
        Assert.True(r.Equilibrium.IsSatisfied());
        // Cargas autoequilibradas numa viga isostática: sem reações.
        Near(0, r.Reaction(1).Fz, absolute: 1e-9);
        Near(0, r.Reaction(3).Fz, absolute: 1e-9);
        Near(0.16564, r.Displacement(2).Uz, relative: 0.035);
        Near(-2004.3, r.InternalForcesAt(1, 180).My, relative: 0.035);
        // Mesmo método do modelo A do SAP2000 (protensão por cargas).
        Near(0.17028, r.Displacement(2).Uz, relative: 3e-3);
        Near(-2061.5, r.InternalForcesAt(1, 180).My, relative: 3e-3);
        // Força no cabo: 220 kip menos 4,6 na ancoragem ativa; perda por atrito de cerca de 9% até a outra ponta
        // (cálculo manual linearizado: 1 − 0,05438 − 0,036 = 0,9096; lei exponencial da NBR 6118: e^−0,0904 = 0,9136).
        Near(220 - 4.6, forces[0], relative: 2e-3);
        Near(220 * Math.Exp(-(0.05438 + 0.036)) - 4.6, forcesRight[^1], relative: 3e-3);
    }

    /// <summary>
    /// Protensão com cabo reto excêntrico e sem perdas: viga biapoiada com momento constante −P·e, contraflecha
    /// P·e·L²/(8EI) e normal −P (carga equivalente; Lin e Burns). Com cabo parabólico de flecha f e pontas no eixo,
    /// a carga equivalente é uniforme, w = 8·P·f/L², e a contraflecha é 5wL⁴/(384EI), a menos da inclinação do cabo.
    /// </summary>
    [Fact]
    public void Protensao_com_cabo_reto_e_com_cabo_parabolico_confere_com_a_carga_equivalente()
    {
        const double l = 12, p = 1000, e = -0.25;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, l, 0);
        var beam = model.AddMember(new Member(1, a, b, PlaneSection, Steel));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(b));

        var straight = new LoadCase("reto");
        PrestressLoads.AddTo(straight, new PrestressTendon(beam, p, new[] { (0.0, e), (l, e) }));
        var r = LinearStaticAnalysis.Run(model, straight);
        // Cabo abaixo do eixo (e < 0): traciona em cima, momento negativo, contraflecha para cima.
        Near(p * e, r.InternalForcesAt(1, l / 2).My, relative: 1e-9);
        Near(-p, r.InternalForcesAt(1, l / 2).N, relative: 1e-9);
        Near(-p * e * l * l / (8 * EI), Deflection(model, straight, l / 2), relative: 1e-6);

        const double sag = 0.02;
        var parabolic = new LoadCase("parabólico");
        PrestressLoads.AddTo(parabolic, PrestressTendon.Parabolic(beam, p, 0, -sag, 0, segments: 200));
        var w = 8 * p * sag / (l * l);
        Near(5 * w * Math.Pow(l, 4) / (384 * EI), Deflection(model, parabolic, l / 2), relative: 2e-4);
        var rp = LinearStaticAnalysis.Run(model, parabolic);
        Near(-p * sag, rp.InternalForcesAt(1, l / 2).My, relative: 2e-4);
    }

    /// <summary>
    /// Cabo reto com excentricidade nos dois eixos da seção, em balanço no espaço: N = −P, |My| = P·|ez|,
    /// |Mz| = P·|ey| e a ponta se curva para o lado do cabo, com P·e·L²/(2·E·I) em cada plano (carga equivalente;
    /// Lin e Burns, Design of Prestressed Concrete Structures, 3ª ed., cap. 1, conceito de carga equivalente). Dois
    /// cabos simétricos na mesma barra anulam a flexão e somam a compressão.
    /// </summary>
    [Fact]
    public void Protensao_com_excentricidade_nos_dois_eixos_e_varios_cabos_na_barra()
    {
        const double l = 6, p = 800, ey = 0.12, ez = -0.2, e = 2.5e7, area = 0.3, iy = 0.009, iz = 0.004;
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, l, 0, 0);
        var beam = model.AddMember(new Member(1, a, b, new Section("s", area, iy, iz, 0.01), new Material("c", e, 0, e / 2.4)));
        model.AddSupport(Support.Fixed(a));

        var one = new LoadCase("um cabo");
        PrestressLoads.AddTo(one, new PrestressTendon(beam, p, new[] { (0.0, ez), (l, ez) }) { LateralProfile = new[] { ey, ey } });
        var r = LinearStaticAnalysis.Run(model, one);
        var f = r.InternalForcesAt(1, l / 2);
        Near(-p, f.N, relative: 1e-9);
        Near(p * Math.Abs(ez), Math.Abs(f.My), relative: 1e-9);
        Near(p * Math.Abs(ey), Math.Abs(f.Mz), relative: 1e-9);
        Near(0, f.T, absolute: 1e-9);
        Near(p * ey * l * l / (2 * e * iz), r.Displacement(2).Uy, relative: 1e-9);
        Near(p * ez * l * l / (2 * e * iy), r.Displacement(2).Uz, relative: 1e-9);

        var two = new LoadCase("dois cabos");
        PrestressLoads.AddTo(two, new PrestressTendon(beam, p, new[] { (0.0, ez), (l, ez) }) { LateralProfile = new[] { ey, ey } });
        PrestressLoads.AddTo(two, new PrestressTendon(beam, p, new[] { (0.0, -ez), (l, -ez) }) { LateralProfile = new[] { -ey, -ey } });
        var r2 = LinearStaticAnalysis.Run(model, two);
        Near(-2 * p, r2.InternalForcesAt(1, l / 2).N, relative: 1e-9);
        Near(0, r2.InternalForcesAt(1, l / 2).My, absolute: 1e-9);
        Near(0, r2.Displacement(2).Uy, absolute: 1e-12);
        Near(-2 * p * l / (e * area), r2.Displacement(2).Ux, relative: 1e-9);
    }

    /// <summary>
    /// Cabo que atravessa duas barras em sequência: as forças por trecho (com atrito acumulado de ponta a ponta) e a
    /// resposta são as mesmas do cabo numa barra única com o mesmo traçado; no nó do meio, a contraflecha do cabo
    /// parabólico sem perdas é 5·w·L⁴/(384·E·I), w = 8·P·f/L² (carga equivalente; Lin e Burns, 3ª ed., cap. 1).
    /// </summary>
    [Fact]
    public void Protensao_com_cabo_que_atravessa_varias_barras()
    {
        const double l = 12, p = 1000, sag = 0.02;
        var whole = StructuralModel.Plane();
        var a = whole.AddPlaneNode(1, 0, 0);
        var b = whole.AddPlaneNode(2, l, 0);
        var beam = whole.AddMember(new Member(1, a, b, PlaneSection, Steel));
        whole.AddSupport(Support.Pinned(a));
        whole.AddSupport(Support.RollerZ(b));

        var split = StructuralModel.Plane();
        var s1 = split.AddPlaneNode(1, 0, 0);
        var s2 = split.AddPlaneNode(2, l / 2, 0);
        var s3 = split.AddPlaneNode(3, l, 0);
        var left = split.AddMember(new Member(1, s1, s2, PlaneSection, Steel));
        var right = split.AddMember(new Member(2, s2, s3, PlaneSection, Steel));
        split.AddSupport(Support.Pinned(s1));
        split.AddSupport(Support.RollerZ(s3));

        var reference = PrestressTendon.Parabolic(beam, p, 0, -sag, 0, segments: 200) with { CurvatureFriction = 0.2, Wobble = 0.002 };
        var lcWhole = new LoadCase("inteira");
        var forcesWhole = PrestressLoads.AddTo(lcWhole, reference);
        var lcSplit = new LoadCase("duas barras");
        var forcesSplit = PrestressLoads.AddTo(lcSplit, new PrestressTendon(left, p, reference.Profile)
        {
            CurvatureFriction = 0.2, Wobble = 0.002, Continuation = new[] { right },
        });
        Assert.Equal(forcesWhole, forcesSplit);
        var rw = LinearStaticAnalysis.Run(whole, lcWhole);
        var rs = LinearStaticAnalysis.Run(split, lcSplit);
        Near(rw.InternalForcesAt(1, l / 2).My, rs.InternalForcesAt(1, l / 2).My, relative: 1e-9);
        Near(rw.InternalForcesAt(1, 0.75 * l).My, rs.InternalForcesAt(2, 0.25 * l).My, relative: 1e-9);
        Near(rw.Displacement(2).Ux, rs.Displacement(3).Ux, relative: 1e-9);

        var free = new LoadCase("sem perdas");
        PrestressLoads.AddTo(free, new PrestressTendon(left, p, reference.Profile) { Continuation = new[] { right } });
        var w = 8 * p * sag / (l * l);
        Near(5 * w * Math.Pow(l, 4) / (384 * EI), LinearStaticAnalysis.Run(split, free).Displacement(2).Uz, relative: 2e-4);
    }

    /// <summary>Flecha numa seção interna: resolve o mesmo caso com um nó a mais na seção.</summary>
    private static double Deflection(StructuralModel source, LoadCase lc, double x)
    {
        // A viga dos testes tem uma barra só; a flecha no meio sai da integração do diagrama de momentos (carga
        // unitária): δ = ∫ M·m/EI dx, com m = x/2 até o meio.
        var r = LinearStaticAnalysis.Run(source, lc);
        var l = source.Members.First().Length;
        const int n = 2000;
        var sum = 0.0;
        for (var i = 0; i < n; i++)
        {
            var s = l * (i + 0.5) / n;
            var unit = s <= x ? s * (l - x) / l : x * (l - s) / l;
            sum += r.InternalForcesAt(1, s).My * unit * l / n;
        }

        return -sum / EI;
    }

    /// <summary>
    /// CSiBridge, Exemplo 1-030 (Moving Loads): ponte biapoiada de 40 ft. Veículo H20-44 (eixos de 8 e 32 kip a 14 ft)
    /// e carga de faixa H20-44L (0,640 kip/ft mais 18 kip para momento ou 26 kip para os demais efeitos).
    /// AASHTO (1990, Apêndice A): momento máximo de 346,0 kip·ft e reação máxima de 38,8 kip; só com o caminhão,
    /// reação de 37,2 kip. O programa de referência, com seções a cada 2 ft, dá 345,6 kip·ft.
    /// </summary>
    [Fact]
    public void CSiBridge_1_030_cargas_moveis_em_ponte_biapoiada()
    {
        var mat = new Material("1-030", 518400);
        var sec = Section.Plane("laje", 18, 12 * 1.5 * 1.5 * 1.5 / 12);
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 40, 0);
        var beam = model.AddMember(new Member(1, a, b, sec, mat));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(b));
        var truck = new Vehicle("H20-44") { Axles = new[] { (0.0, 8.0), (14.0, 32.0) } };
        var laneLoad = new Vehicle("H20-44L") { UniformLoad = 0.640, FloatingLoad = 26, FloatingLoadForMoment = 18 };

        // Seções a cada 2 ft, como no exemplo, mais a seção teórica do máximo (a 1,4 ft do meio).
        var sections = Enumerable.Range(0, 21).Select(i => 2.0 * i).Append(18.6).ToArray();
        var quantities = sections.Select(x => (Func<AnalysisResult, double>)(r => r.InternalForcesAt(1, x).My))
            .Append(r => r.Reaction(1).Fz).ToArray();
        var lines = MovingLoadAnalysis.InfluenceLines(model, new[] { beam }, 0.2, quantities);
        var reaction = lines[^1];

        // Linha de influência do momento no meio do vão: triângulo de altura L/4.
        Near(10, lines[10].Values.Max(), relative: 1e-9);
        Near(1, reaction.Values[0], relative: 1e-9);

        var truckMoments = lines.Take(sections.Length).Select(line => line.Extremes(truck, 0.1, isMoment: true).Max).ToArray();
        var laneMoments = lines.Take(sections.Length).Select(line => line.Extremes(laneLoad, 0.1, isMoment: true).Max).ToArray();
        _out.WriteLine($"M caminhão = {truckMoments.Take(21).Max()} / {truckMoments[^1]}; M faixa = {laneMoments.Max()}; R = {reaction.Extremes(truck, 0.1).Max} / {reaction.Extremes(laneLoad, 0.1).Max}");

        // Máximo teórico: 40 kip de resultante, com o meio do vão entre a resultante e o eixo de 32 kip.
        Near(40.0 / 40 * 18.6 * 18.6, truckMoments[^1], relative: 1e-4);
        Near(346.0, truckMoments[^1], relative: 5e-4);
        Near(345.6, truckMoments.Take(21).Max(), relative: 5e-4);
        // A carga de faixa dá 0,64·40²/8 + 18·40/4 = 308 kip·ft: quem governa o momento é o caminhão.
        Near(308, laneMoments.Max(), relative: 1e-9);
        Near(37.2, reaction.Extremes(truck, 0.1).Max, relative: 1e-9);
        Near(38.8, reaction.Extremes(laneLoad, 0.1).Max, relative: 1e-9);
    }

    /// <summary>
    /// Cortante logo à direita do apoio de uma viga com balanços (0 a 18 m, apoios em 3 e 15 m): pelo equilíbrio do
    /// balanço, a linha vale 1 para carga em (15, 18] e 0 no resto, com salto no apoio. Trem-tipo de eixos de 20 e 10 kN
    /// a 3 m e 10 kN/m: os dois eixos cabem no balanço, 20 + 10 + 10·3 = 60 kN (caso do Martha 10.7 apontado pela
    /// frente Vento). Antes a linha guardava um só valor no apoio e o eixo de 10 kN não alcançava o salto (50 kN).
    /// </summary>
    [Fact]
    public void Eixo_alcanca_o_salto_da_cortante_no_apoio()
    {
        var model = StructuralModel.Plane();
        var nodes = new[] { 0.0, 3, 9, 15, 18 }.Select((x, i) => model.AddPlaneNode(i + 1, x, 0)).ToArray();
        var lane = Enumerable.Range(0, 4).Select(i => model.AddMember(Frame(i + 1, nodes[i], nodes[i + 1]))).ToArray();
        model.AddSupport(Support.Pinned(nodes[1]));
        model.AddSupport(Support.RollerZ(nodes[3]));

        var line = MovingLoadAnalysis.InfluenceLine(model, lane, 0.25, r => r.InternalForcesAt(4, 0).Vz);
        var vehicle = new Vehicle("trem") { Axles = new[] { (0.0, 20.0), (3.0, 10.0) }, UniformLoad = 10 };
        var (max, min) = line.Extremes(vehicle, 0.25);
        var governing = Math.Abs(max) > Math.Abs(min) ? max : min;
        Near(60, Math.Abs(governing), relative: 1e-6);
        Near(0, Math.Min(Math.Abs(max), Math.Abs(min)), absolute: 1e-6);
    }

    /// <summary>
    /// Linha de influência em viga contínua de dois vãos iguais (hiperestática): reação no apoio central para carga
    /// no meio de um vão = 11/16 e momento negativo no apoio = −3L/32 (tabelas de vigas contínuas; Hibbeler,
    /// Análise das Estruturas, 8ª ed., seção 10.10). A carga distribuída de faixa só entra onde é desfavorável.
    /// </summary>
    [Fact]
    public void Linha_de_influencia_de_viga_continua()
    {
        const double l = 6;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, l, 0);
        var c = model.AddPlaneNode(3, 2 * l, 0);
        var first = model.AddMember(Frame(1, a, b));
        var second = model.AddMember(Frame(2, b, c));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(b));
        model.AddSupport(Support.RollerZ(c));

        var lines = MovingLoadAnalysis.InfluenceLines(model, new[] { first, second }, l / 20, new Func<AnalysisResult, double>[]
        {
            r => r.Reaction(2).Fz,
            r => r.InternalForcesAt(1, l).My,
            r => r.InternalForcesAt(1, l / 2).My,
        });

        Near(11.0 / 16, lines[0].At(l / 2), relative: 1e-9);
        Near(-3 * l / 32, lines[1].At(l / 2), relative: 1e-9);
        Near(lines[1].At(l / 2), lines[1].At(1.5 * l), relative: 1e-9);

        // Carga uniforme q: momento no apoio com os dois vãos carregados = −qL²/8; momento positivo máximo no meio
        // do 1º vão com só esse vão carregado: área positiva da linha de influência.
        var uniform = new Vehicle("q") { UniformLoad = 1 };
        Near(-l * l / 8, lines[1].Extremes(uniform, l / 20).Min, relative: 3e-3);
        Near(0, lines[1].Extremes(uniform, l / 20).Max, absolute: 1e-9);
        var mid = lines[2].Extremes(uniform, l / 20);
        // Só o 1º vão carregado: M(L/2) = qL²/8 − (qL²/16)/2 = 3qL²/32; só o 2º: −qL²/32.
        Near(3 * l * l / 32, mid.Max, relative: 3e-3);
        Near(-l * l / 32, mid.Min, relative: 3e-3);
    }

    /// <summary>
    /// Várias faixas: longarina biapoiada de 20 m que recebe duas faixas. Soluções fechadas da viga biapoiada: eixo P no meio, M = P·L/4; carga
    /// distribuída, M = q·L²/8 (Hibbeler, Análise das Estruturas, 8ª ed., cap. 6). Com fatores de presença
    /// simultânea vale a pior combinação de faixas carregadas.
    /// </summary>
    [Fact]
    public void Cargas_moveis_em_varias_faixas()
    {
        const double span = 20, p = 150, q = 5;
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, span / 2, 0);
        var n3 = model.AddPlaneNode(3, span, 0);
        var a = model.AddMember(Frame(1, n1, n2));
        var b = model.AddMember(Frame(2, n2, n3));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.RollerZ(n3));
        var line = MovingLoadAnalysis.InfluenceLine(model, new[] { a, b }, 0.5, r => r.InternalForcesAt(1, span / 2).My);
        var truck = new Vehicle("eixo") { Axles = new[] { (0.0, p) }, UniformLoad = q };
        var single = line.Extremes(truck, 0.25, isMoment: true);
        var one = p * span / 4 + q * span * span / 8;
        Near(one, single.Max, relative: 1e-9);

        // Duas faixas iguais sobre a mesma longarina.
        var lanes = new[] { (line, truck), (line, truck) };
        Near(2 * one, MovingLoadAnalysis.Extremes(lanes, 0.25, true).Max, relative: 1e-9);
        Near(2 * one, MovingLoadAnalysis.Extremes(lanes, 0.25, true, new[] { 1.2, 1.0 }).Max, relative: 1e-9);   // 2 × 1,0 > 1,2
        Near(1.2 * one, MovingLoadAnalysis.Extremes(lanes, 0.25, true, new[] { 1.2, 0.5 }).Max, relative: 1e-9); // 1,2 > 2 × 0,5
        Near(0, MovingLoadAnalysis.Extremes(lanes, 0.25, true).Min, absolute: 1e-9);

        // Um só veículo: os eixos numa faixa e a carga distribuída nas duas.
        var alone = MovingLoadAnalysis.ExtremesWithSingleVehicle(new[] { line, line }, truck, 0.25, true);
        Near(p * span / 4 + 2 * q * span * span / 8, alone.Max, relative: 1e-9);

        // Uma faixa que alivia (linha de influência negativa) não é carregada para o máximo e é a que dá o mínimo.
        var relief = new InfluenceLine(line.Stations, line.Values.Select(v => -0.3 * v).ToArray());
        var mixed = MovingLoadAnalysis.Extremes(new[] { (line, truck), (relief, truck) }, 0.25, true);
        Near(one, mixed.Max, relative: 1e-9);
        Near(-0.3 * one, mixed.Min, relative: 1e-9);
    }

    /// <summary>
    /// Superfície de influência num tabuleiro de cascas biapoiado (8 × 3 m): a grandeza é o momento total na seção do
    /// meio do vão (corte nas cascas), que é isostático — a superfície reproduz a linha de influência da viga,
    /// x/2 até o meio (Hibbeler, Análise das Estruturas, 8ª ed., cap. 6), em qualquer posição transversal. Veículo de
    /// dois eixos de duas rodas (P por roda, 3 m entre eixos): M = 2P·L/4 + 2P·(L/2 − 3)/2; multidão q: q·b·L²/8.
    /// </summary>
    [Fact]
    public void Superficie_de_influencia_em_tabuleiro_de_cascas()
    {
        const double span = 8, width = 3, wheel = 75, crowd = 5;
        var model = new StructuralModel();
        var mat = new Material("C40", 35e6, 0, 17.5e6);
        var mesh = Reacao.Core.Meshing.PanelMesher.Quadrilateral(
            model, new(0, 0, 0), new(span, 0, 0), new(span, width, 0), new(0, width, 0), 16, 6,
            new Reacao.Core.Meshing.PanelProperties(0.3, mat));
        foreach (var n in mesh.Edge(3))
        {
            model.AddSupport(new Support(n, new[] { true, n.Y == 0, true, false, false, false }));
        }

        foreach (var n in mesh.Edge(1))
        {
            model.AddSupport(new Support(n, new[] { false, n.Y == 0, true, false, false, false }));
        }

        var cut = mesh.Nodes.Where(n => Math.Abs(n.X - span / 2) < 1e-9).ToList();
        var right = mesh.Shells.Where(s => s.LocalAxes().Center.X > span / 2).ToList();
        var centre = new Vector3(span / 2, width / 2, 0);
        var surface = MovingLoadAnalysis.InfluenceSurface(model, mesh.Shells, r => Math.Abs(r.SectionCut(cut, right, about: centre).My));
        foreach (var (x, y) in new[] { (4.0, 1.5), (2.0, 0.3), (5.1, 2.9), (6.37, 1.11), (0.8, 2.0) })
        {
            Near(Math.Min(x, span - x) / 2, surface.At(new Vector3(x, y, 0)), relative: 1e-6);
        }

        Near(0, surface.At(new Vector3(9, 1, 0)), absolute: 1e-12);
        var truck = new SurfaceVehicle("dois eixos", new[] { (0.0, 1.0, wheel), (0.0, -1.0, wheel), (3.0, 1.0, wheel), (3.0, -1.0, wheel) })
        {
            UniformLoad = crowd,
        };
        var extremes = surface.Extremes(truck, new Vector3(0, width / 2, 0), new Vector3(span, width / 2, 0), 0.25, new[] { -0.4, 0.0, 0.4 });
        var expected = 2 * wheel * span / 4 + 2 * wheel * (span / 2 - 3) / 2 + crowd * width * span * span / 8;
        Near(expected, extremes.Max, relative: 1e-6);
        Near(0, extremes.Min, absolute: 1e-9);
    }
}
