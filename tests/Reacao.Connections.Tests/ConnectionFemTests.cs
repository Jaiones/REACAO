using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Elementos finitos de casca da ligação (8.6a, ADR 0162): equilíbrio e flexão do trecho da viga em forma fechada.</summary>
public class ConnectionFemTests
{
    // Pilar CS 300 × 62 do nó 3 (z = 0) ao nó 1 (z = 3), contínuo até o nó 4 (z = 6); viga VS 450 × 51 do nó 1 ao nó 2, ao longo de +X.
    private static StructuralModel Model()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string designation) =>
            new(designation, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, designation) };
        var n1 = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), n1, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, n1, model.AddNode(2, 6, 0, 3), Profile("VS 450 x 51"), steel));
        model.AddMember(new Member(4, n1, model.AddNode(4, 0, 0, 6), Profile("CS 300 x 62"), steel));
        return model;
    }

    [Fact]
    public void Reacoes_equilibram_a_cortante_da_viga()
    {
        var model = Model();
        var g = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.ShearPlate(model, 1, 1, 1, 2));
        var r = ConnectionFem.Analyze(model, g, new[] { new MemberLoad(2, new Vector3(0, 0, -100), Vector3.Zero) }, meshSize: 0.04);
        Assert.Equal(100, r.Result.Reactions.Sum(x => x.Fz), 1e-6);
        Assert.Equal(0, r.Result.Reactions.Sum(x => x.Fx), 1e-6);

        // Chapa, viga e pilar com tensão (no regime linear os picos junto aos furos passam de f_y: a 8.6b limita pela
        // deformação plástica).
        Assert.Equal(new[] { -4, -2, -1, 2 }, r.Parts.Select(p => p.Part).Order());
        Assert.All(r.Parts, p => Assert.True(p.MaxVonMises > 0 && p.Fy == 250e3));
    }

    [Fact]
    public void Mesa_da_viga_longe_da_ligacao_segue_Navier()
    {
        // VS 450 × 51: d 450, b_f 200, t_f 9,5, t_w 6,3 mm; casca pela superfície média, h_m = (d − t_f)/2.
        const double m = 50, bf = 0.2, tf = 0.0095, tw = 0.0063, hm = (0.45 - 0.0095) / 2;
        const double inertia = tw * 8 * hm * hm * hm / 12 + 2 * bf * tf * hm * hm;
        var model = Model();
        var g = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.EndPlate(model, 1, 1, 1, 2));
        // Trecho de 4·d (de 0,16 a 1,96 m), para a meia-distância ficar longe das pontas (Saint-Venant).
        var r = ConnectionFem.Analyze(model, g, new[] { new MemberLoad(2, Vector3.Zero, new Vector3(0, m, 0)) }, meshSize: 0.04, depths: 4);

        // Mesa de cima, a meio do trecho: σ = M·h_m/I, só membrana.
        var flange = r.ShellPart.Where(p => p.Value == -2).Select(p => r.Mesh.GetShell(p.Key))
            .Where(s => s.LocalAxes().Center is var c && c.Z > 3 + hm - 1e-6 && c.X > 0.9 && c.X < 1.1).ToList();
        Assert.NotEmpty(flange);
        var sigma = flange.Average(s => r.Result.ShellStress(s.Id).Middle.VonMises);
        Assert.Equal(m * hm / inertia, sigma, m * hm / inertia * 0.03);
    }

    // Base padrão do pilar 1 no nó 3 (z = 0): placa de 25 mm de z = −0,025 a 0; as molas do concreto ficam presas a 1 m
    // abaixo da placa e as pontas dos 4 chumbadores de 19 mm a 8·d = 0,152 m abaixo do plano deles.
    private static (double Concrete, double Anchors, ConnectionFemResult Fem) Base(MemberLoad load)
    {
        var model = Model();
        var g = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.ColumnBase(model, 1, 3, 1));
        var r = ConnectionFem.Analyze(model, g, new[] { load }, meshSize: 0.04);
        var concrete = r.Result.Reactions.Where(x => r.Mesh.GetNode(x.NodeId).Z < -0.5).Sum(x => x.Fz);
        var anchors = r.Result.Reactions.Where(x => r.Mesh.GetNode(x.NodeId).Z >= -0.5).Sum(x => x.Fz);
        return (concrete, anchors, r);
    }

    [Fact]
    public void Base_comprimida_apoia_no_concreto_e_tracionada_so_nos_chumbadores()
    {
        // Placa rígida: o concreto (E_c·√A/1,275, EN 1993-1-8, tabela 6.11, componente 13; A = 0,46 × 0,35 m) e os
        // chumbadores (4 × E·A_s/8d, componente 16) em paralelo: 7,55 × 10⁶ e 1,49 × 10⁶ kN/m, 83% no concreto.
        var (concrete, anchors, fem) = Base(new MemberLoad(1, new Vector3(0, 0, -300), Vector3.Zero));
        Assert.Equal(300, concrete + anchors, 1e-6);
        Assert.InRange(concrete / 300, 0.75, 0.9);
        Assert.Equal(new[] { -1, 1 }, fem.Parts.Select(p => p.Part).Order());

        // Arrancamento: o concreto não puxa; só a alavanca nas bordas da placa (fora dos chumbadores) encosta nele.
        (concrete, anchors, fem) = Base(new MemberLoad(1, new Vector3(0, 0, 100), Vector3.Zero));
        Assert.All(fem.Result.Reactions.Where(x => fem.Mesh.GetNode(x.NodeId).Z < -0.5), x => Assert.True(x.Fz > -1e-9));
        Assert.InRange(concrete, 0, 5);
        Assert.Equal(-100, concrete + anchors, 1e-6);
    }

    [Fact]
    public void Flambagem_da_mesa_do_pilar_comprimido()
    {
        // CS 300 × 62 (b_f 300, t_f 9,5, t_w 8 mm) com 1000 kN: σ = P/A, A = 2·0,3·0,0095 + 0,2905·0,008 = 0,00802 m².
        // Aba da mesa (b = 0,15 m pela superfície média, a = 0,6 m), uma borda livre: σ_cr = k·π²E/(12(1 − ν²))·(t/b)².
        // A alma e as pontas soldadas prendem em parte a borda e as pontas, então k fica entre a aba apoiada,
        // k = 0,425 + (b/a)², e a aba engastada na borda longa, k = 1,277 (Timoshenko e Gere, Theory of Elastic
        // Stability, 2. ed., 9.3 e 9.4).
        var model = Model();
        var g = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.ColumnBase(model, 1, 3, 1));
        MemberLoad Load(double p) => new(1, new Vector3(0, 0, -p), Vector3.Zero);
        var r = ConnectionFem.Buckling(model, g, new[] { Load(1000) }, modes: 2, meshSize: 0.04);
        const double b = 0.15, a = 0.6, t = 0.0095, area = 2 * 0.3 * 0.0095 + 0.2905 * 0.008;
        double Factor(double k) => k * Math.PI * Math.PI * 200e6 / (12 * (1 - 0.3 * 0.3)) * (t / b) * (t / b) / (1000 / area);
        Assert.Equal(2, r.Buckling.Modes.Count);
        var first = r.Buckling.Modes[0].Factor;
        Assert.InRange(first, Factor(0.425 + b * b / (a * a)), Factor(1.277));

        // O modo é da mesa do pilar.
        var top = r.Buckling.Modes[0].Shape.MaxBy(x => Math.Abs(x.Value.Ux) + Math.Abs(x.Value.Uy) + Math.Abs(x.Value.Uz)).Key;
        var shell = r.Linear.Mesh.Shells.First(s => s.Nodes.Any(n => n.Id == top));
        Assert.Equal(-1, r.Linear.ShellPart[shell.Id]);

        // Linear: o dobro da carga, metade do fator.
        var twice = ConnectionFem.Buckling(model, g, new[] { Load(2000) }, modes: 1, meshSize: 0.04);
        Assert.Equal(first / 2, twice.Buckling.Modes[0].Factor, first * 1e-6);
    }

    [Fact]
    public void Flambagem_da_articulada_prende_a_ponta_da_viga_para_o_lado()
    {
        // Cantoneira dupla com 100 kN de cortante: com a ponta do trecho livre, o 1º modo é o trecho da viga tombando de
        // lado, preso só pelas cantoneiras (fator ~0,11, espúrio: na estrutura o resto da viga segura a ponta). Presa
        // para o lado e na torção, o 1º fator sobe para o 2º da malha livre (~4,2), da flambagem local.
        var model = Model();
        var g = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.DoubleAngle(model, 1, 1, 1, 2));
        var loads = new[] { new MemberLoad(2, new Vector3(0, 0, -100), Vector3.Zero) };
        var free = ConnectionFem.Buckling(model, g, loads, modes: 2, meshSize: 0.04, holdEnds: false).Buckling.Modes;
        var held = ConnectionFem.Buckling(model, g, loads, modes: 1, meshSize: 0.04).Buckling.Modes[0].Factor;
        Assert.True(free[0].Factor < 0.5, $"livre: {free[0].Factor}");
        Assert.Equal(free[1].Factor, held, free[1].Factor * 0.02);
    }

    [Fact]
    public void Base_com_momento_comprime_o_concreto_so_de_um_lado()
    {
        // Momento de 40 kN·m em torno de y com 100 kN de compressão: e = 0,4 m passa do núcleo, a placa levanta de um lado.
        var (concrete, anchors, fem) = Base(new MemberLoad(1, new Vector3(0, 0, -100), new Vector3(0, 40, 0)));
        Assert.Equal(100, concrete + anchors, 1e-6);
        var pressed = fem.Result.Reactions.Where(x => fem.Mesh.GetNode(x.NodeId).Z < -0.5 && x.Fz > 1e-9).Select(x => fem.Mesh.GetNode(x.NodeId).X).ToList();
        Assert.NotEmpty(pressed);
        Assert.True(pressed.Count < fem.Result.Reactions.Count(x => fem.Mesh.GetNode(x.NodeId).Z < -0.5));
        Assert.All(pressed, x => Assert.True(x > 0));
    }

    [Fact]
    public void Rigidez_da_chapa_de_extremidade_na_ordem_do_metodo_dos_componentes()
    {
        // Referência: S_j,ini pelo método dos componentes da EN 1993-1-8, 6.3 (ConnectionStiffness). Os dois modelos
        // diferem (casca contínua × molas), então só se exige a mesma ordem de grandeza.
        var model = Model();
        var end = ConnectionDefaults.EndPlate(model, 1, 1, 1, 2);
        var components = ConnectionStiffness.Initial(model, end).Initial!.Value;
        var fem = ConnectionFem.RotationalStiffness(model, ConnectionTemplates.ToGeneric(model, end), meshSize: 0.04);
        Assert.InRange(fem.Initial / components, 0.5, 2.0);

        // A chapa de cisalhamento gira bem mais que a de extremidade.
        var shear = ConnectionFem.RotationalStiffness(model, ConnectionTemplates.ToGeneric(model, ConnectionDefaults.ShearPlate(model, 2, 1, 1, 2)), meshSize: 0.04);
        Assert.True(shear.Initial < fem.Initial / 3);
    }

    [Fact]
    public void Plastica_no_topo_do_pilar_converge_sem_tira_fina_acima_da_chapa_de_topo()
    {
        // Regressão: viga no topo do pilar (pilar prolongado e chapa de topo a meia espessura da ponta). A sobra de meia
        // espessura acima da chapa de topo virava uma tira de cascas de ~5 mm que escoava primeiro (λ ≈ 0,95, ainda com
        // 0,92·f_y na análise linear) e a análise elastoplástica não convergia; na malha a chapa de topo fica na ponta.
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string d) => new(d, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, d) };
        var top = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), top, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, top, model.AddNode(2, 6, 0, 3), Profile("VS 450 x 51"), steel));
        var g = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.EndPlate(model, 1, 1, 1, 2));
        Assert.Contains(g.Operations, o => o is StiffenerOperation);
        var plastic = ConnectionFem.Plastic(model, g, new[] { new MemberLoad(2, new Vector3(0, 0, -80), new Vector3(0, -40, 0)) }, meshSize: 0.06, steps: 3);
        Assert.True(plastic.Converged, plastic.Problem);
        Assert.True(plastic.Ok);
    }

    [Fact]
    public void Plastica_com_carga_baixa_fica_elastica_e_acima_do_momento_plastico_da_viga_nao_atende()
    {
        var model = Model();
        var g = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.EndPlate(model, 1, 1, 1, 2));

        // 10 kN·m: nada plastifica e, na mesa de cima a meio do trecho da viga (flexão pura), o von Mises é o da análise linear.
        var low = new[] { new MemberLoad(2, Vector3.Zero, new Vector3(0, 10, 0)) };
        var plastic = ConnectionFem.Plastic(model, g, low, meshSize: 0.04, steps: 2);
        Assert.True(plastic.Ok);
        Assert.All(plastic.Parts, p => Assert.Equal(0, p.PlasticStrain));
        var flange = plastic.Linear.ShellPart.Where(p => p.Value == -2).Select(p => plastic.Linear.Mesh.GetShell(p.Key))
            .Where(s => s.LocalAxes().Center is var c && c.Z > 3.2 && c.X > 0.55 && c.X < 0.7).ToList();
        Assert.NotEmpty(flange);
        var linear = flange.Average(s => plastic.Linear.Result.ShellStress(s.Id).Middle.VonMises);
        // 5%: a casca em camadas e a casca linear são formulações diferentes (pontos de integração e cortante).
        Assert.Equal(linear, flange.Average(s => plastic.Step!.VonMises[s.Id]), linear * 0.05);

        // Duas vezes o momento plástico da viga pela superfície média (Z = b_f·t_f·2h_m + t_w·(2h_m)²/4, f_y = 250 MPa):
        // nenhuma ligação passa disso; a análise não chega à carga.
        const double bf = 0.2, tf = 0.0095, tw = 0.0063, hm = (0.45 - 0.0095) / 2;
        const double mpl = 250e3 * (bf * tf * 2 * hm + tw * 4 * hm * hm / 4);
        var high = ConnectionFem.Plastic(model, g, new[] { new MemberLoad(2, Vector3.Zero, new Vector3(0, 2 * mpl, 0)) }, meshSize: 0.04, steps: 4);
        Assert.False(high.Ok);
    }

    private static GenericConnection Plus(GenericConnection g, params ConnectionOperation[] ops) =>
        new(g.Id, g.Node, g.SupportingMember, g.SupportedMember, g.Face, g.Operations.Concat(ops).ToList());

    [Fact]
    public void Operacao_de_contato_tira_ou_solda_a_chapa_de_extremidade_no_pilar()
    {
        // Mesma chapa de extremidade: só pelos parafusos (sem contato), encostada (padrão) e soldada no pilar. A rigidez
        // à rotação cresce nessa ordem; o contato não mexe no equilíbrio.
        var model = Model();
        var g = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.EndPlate(model, 1, 1, 1, 2));
        double S(ContactKind? kind) => ConnectionFem.RotationalStiffness(model,
            kind is { } k ? Plus(g, new ContactOperation(10, 2, -1, k)) : g, meshSize: 0.05).Initial;
        var (free, touching, welded) = (S(ContactKind.NoContact), S(null), S(ContactKind.Welded));
        Assert.Equal(touching, S(ContactKind.Contact), touching * 1e-9);
        Assert.True(free < touching && touching < welded, $"{free:E3} {touching:E3} {welded:E3}");
    }

    [Fact]
    public void Enrijecedores_do_pilar_na_altura_das_mesas_da_viga_aumentam_a_rigidez()
    {
        // Enrijecedores dos dois lados da alma do pilar, na altura da superfície média da mesa de baixo da VS 450 × 51
        // (h_m = 0,22025 m abaixo do nó; o pilar de cima não é barra da ligação): a alma deixa de amassar e a rigidez à rotação sobe (EN 1993-1-8, 6.3.2:
        // painel da alma e alma comprimida com enrijecedor têm rigidez infinita).
        const double hm = (0.45 - 0.0095) / 2;
        var model = Model();
        var g = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.EndPlate(model, 1, 1, 1, 2));
        var steel = g.Operations.OfType<PlateOperation>().First().Steel;
        var stiffened = Plus(g,
            new StiffenerOperation(10, 1, hm, 0.0095, 0.015, steel, PartSide.Front, true));
        var plain = ConnectionFem.RotationalStiffness(model, g, meshSize: 0.05).Initial;
        var more = ConnectionFem.RotationalStiffness(model, stiffened, meshSize: 0.05).Initial;
        Assert.True(more > 1.1 * plain, $"{plain:E3} {more:E3}");

        var r = ConnectionFem.Analyze(model, stiffened, new[] { new MemberLoad(2, Vector3.Zero, new Vector3(0, 50, 0)) }, meshSize: 0.05);
        Assert.Contains(r.Parts, p => p.Part == 10 && p.MaxVonMises > 0);
        Assert.Equal(2, ConnectionGeometry.Plates(model, stiffened).Single(p => p.Part == 10).Faces.Count / 8);
    }

    [Fact]
    public void Modulo_do_concreto_pelo_fck()
    {
        // NBR 6118:2023, 8.2.8 e tabela 8.1 (granito e gnaisse): C25 → E_cs = 0,8625 × 28 000 = 24 150 MPa; C60 →
        // E_ci = 21 500·(7,25)^⅓ = 41 612 MPa e α_i = 0,95, E_cs = 39 532 MPa (a tabela arredonda para 24 e 40 GPa).
        Assert.Equal(24.15e6, ConnectionFem.SecantModulus(25e3), 1);
        Assert.Equal(0.95 * 21.5e6 * Math.Cbrt(7.25), ConnectionFem.SecantModulus(60e3), 1);
        Assert.Equal(39.5e6, ConnectionFem.SecantModulus(60e3), 0.05e6);
    }

    [Fact]
    public void Bloco_de_concreto_da_o_modulo_do_apoio_da_placa_de_base()
    {
        var model = Model();
        var g = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.ColumnBase(model, 1, 3, 1));
        var load = new[] { new MemberLoad(1, new Vector3(0, 0, -300), Vector3.Zero) };
        double Concrete(ConnectionFemResult r) => r.Result.Reactions.Where(x => r.Mesh.GetNode(x.NodeId).Z < -0.5).Sum(x => x.Fz);
        var block = Plus(g, new ConcreteBlockOperation(20, 0.8, 0.7, 0.6, 40e3));
        var withBlock = Concrete(ConnectionFem.Analyze(model, block, load, meshSize: 0.04));
        var same = Concrete(ConnectionFem.Analyze(model, g, load, meshSize: 0.04, concreteModulus: ConnectionFem.SecantModulus(40e3)));
        var c25 = Concrete(ConnectionFem.Analyze(model, g, load, meshSize: 0.04));
        Assert.Equal(same, withBlock, 1e-6);
        Assert.True(withBlock > c25);
    }

    [Fact]
    public void Topo_do_pilar_prolongado_equilibra_o_momento_da_viga()
    {
        // Sem o pilar de cima: a chapa de extremidade leva o pilar prolongado (meia altura da chapa) e a chapa de topo.
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string designation) =>
            new(designation, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, designation) };
        var n1 = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), n1, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, n1, model.AddNode(2, 6, 0, 3), Profile("VS 450 x 51"), steel));
        var g = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.EndPlate(model, 1, 1, 1, 2));
        var r = ConnectionFem.Analyze(model, g, new[] { new MemberLoad(2, new Vector3(0, 0, -50), new Vector3(0, 30, 0)) }, meshSize: 0.05);
        Assert.Equal(50, r.Result.Reactions.Sum(x => x.Fz), 1e-6);
        Assert.Contains(r.Parts, p => p.Part == 7 && p.MaxVonMises > 0);
        // A malha do pilar chega à borda de cima da chapa.
        Assert.Equal(3.225, r.ShellPart.Where(x => x.Value == -1).SelectMany(x => r.Mesh.GetShell(x.Key).Nodes).Max(n => n.Z), 1e-9);
    }

    [Fact]
    public void Elos_rigidos_nao_passam_da_rigidez_axial_na_flexao()
    {
        // Elo curto com o I do círculo chegava a 12·E·I/L³ ≈ 1,85 × 10¹⁰ e o pivô das análises de cascas em camadas
        // via uma linha de casca como singular; com I ≤ A·L²/12 a flexão fica em E·A/L.
        var model = Model();
        var g = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.EndPlate(model, 1, 1, 1, 2));
        var r = ConnectionFem.Analyze(model, g, new[] { new MemberLoad(2, Vector3.Zero, new Vector3(0, 10, 0)) }, meshSize: 0.1);
        var links = r.Mesh.Members.Where(m => m.Section.Name == "elo").ToList();
        Assert.NotEmpty(links);
        Assert.All(links, m => Assert.True(12 * m.Section.InertiaY / (m.Length * m.Length) <= m.Section.Area * (1 + 1e-9)));
    }

    [Fact]
    public void Curva_momento_rotacao_comeca_na_rigidez_inicial_e_amolece_ao_escoar()
    {
        // Chapa de extremidade só nos parafusos (sem contato com o pilar), por controle da rotação da ponta até 0,02 rad:
        // o trecho elástico tem a inclinação de S_j,ini da análise linear (8.6c) e, depois do escoamento (aço com
        // inclinação E/1000), a rigidez tangente cai. Nenhuma peça chega a 5%: o resistente é o maior momento da curva.
        var model = Model();
        var g = Plus(ConnectionTemplates.ToGeneric(model, ConnectionDefaults.EndPlate(model, 1, 1, 1, 2)), new ContactOperation(10, 2, -1, ContactKind.NoContact));
        var curve = ConnectionFem.MomentRotation(model, g, momentEd: 10, meshSize: 0.1, steps: 10, rotation: 0.02);
        Assert.Null(curve.Problem);
        Assert.Equal(11, curve.Points.Count);
        var p = curve.Points;
        Assert.Equal(curve.Initial, p[1].Moment / p[1].Rotation, curve.Initial * 0.03);
        Assert.Equal(curve.Initial, curve.Secant!.Value, curve.Initial * 0.03);
        Assert.All(p.Skip(1), x => Assert.True(x.Moment > 0));
        for (var i = 2; i < p.Count; i++)
        {
            Assert.True(p[i].Moment > p[i - 1].Moment);
        }

        var last = (p[^1].Moment - p[^2].Moment) / (p[^1].Rotation - p[^2].Rotation);
        Assert.True(last < 0.75 * curve.Initial && p[^1].PlasticStrain > 0);
        Assert.False(curve.ReachedLimit);
        Assert.Equal(p.Max(x => x.Moment), curve.Resistant);
    }

    [Fact]
    public void Viga_inclinada_soldada_na_chapa_e_parafusada_no_pilar_equilibra()
    {
        // Viga com 10% de inclinação: a chapa fica na mesa do pilar e a viga é cortada pelo plano dela. A malha da viga
        // encosta na chapa (há elos de solda), os parafusos ligam chapa e pilar, e as reações equilibram a carga.
        var model = Model();
        var beam = model.Members.First(m => m.Id == 2);
        model.AddMember(new Member(5, model.Nodes.First(n => n.Id == 1), model.AddNode(5, 6, 0, 3.6), beam.Section, beam.Material));
        var c = ConnectionDefaults.EndPlate(model, 1, 1, 1, 5);
        var g = ConnectionTemplates.ToGeneric(model, c);
        var r = ConnectionFem.Analyze(model, g, new[] { new MemberLoad(5, new Vector3(0, 0, -80), new Vector3(0, 40, 0)) }, meshSize: 0.05);
        Assert.Equal(80, r.Result.Reactions.Sum(x => x.Fz), 1e-6);
        Assert.Contains(r.WeldLinks, w => w.Operation == 4);
        Assert.Contains(r.WeldLinks, w => w.Operation == 5);
        Assert.Equal(c.Bolts.Rows * c.Bolts.Columns, r.BoltLinks.Count);
        // A malha da viga não entra no pilar: começa rente à chapa (x ≥ 159,5 mm − meia espessura da casca).
        Assert.True(r.ShellPart.Where(x => x.Value == -5).SelectMany(x => r.Mesh.GetShell(x.Key).Nodes).Min(n => n.X) > 0.1595 - 0.01);
    }
}
