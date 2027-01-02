using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using CodeSteel = Reacao.Codes.Nbr.SteelGrade;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Forças localizadas da NBR 8800:2024 (5.7) achadas nos nós das pontas da barra I, contra as expressões de 5.7.2 a
/// 5.7.7 e 5.7.9 com os mesmos dados (contas à mão; esforços internos pela convenção de docs/convencoes.md).
/// </summary>
public sealed class LocalForcesAtNodesTests
{
    private static CatalogProfile W(string name) => ProfileCatalogs.Gerdau.TryFind(name, out var p) ? p : throw new InvalidOperationException(name);

    private static readonly CodeSteel Mr250 = new(250e3, 400e3, 200e6, 77e6);

    private sealed class Forces(Dictionary<int, SectionForces[]> data) : IDesignForces
    {
        public Func<double, SectionForces?>? At { get; init; }

        public IReadOnlyList<DesignCombination> Combinations => [new("ELU", true)];

        public SectionForces? ForcesAt(int memberId, string combination, double x) => At?.Invoke(x);

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => data.TryGetValue(memberId, out var s) ? s : [];
    }

    private static ISection Codes(CatalogProfile profile)
    {
        var s = (Reacao.Catalogs.Sections.ISection)profile.Section;
        var q = profile.Properties;
        return new(s.D, s.Bf, s.Tf, s.Tw, s.D - 2 * s.Tf - 2 * s.R, q.Area, q.Ix, q.Iy, q.J, q.Wx, q.Zx);
    }

    private static Member Add(StructuralModel model, int id, Node a, Node b, CatalogProfile p, MemberRole role) =>
        model.AddMember(new Member(id, a, b, p.ToCoreSection(), SteelGrades.MR250.ToCoreMaterial()) { Design = new MemberDesign { Role = role } });

    [Fact]
    public void Viga_sobre_pilar_e_sobre_apoio_verifica_a_alma_e_indica_o_enrijecedor()
    {
        // W 460 x 52 de 6 m com reação R nas duas pontas: no início contínua sobre o topo de um pilar (N = −R; força longe
        // da ponta física: 5.7.3.2-a) com 5k e 5.7.4.2-a) com 0,66), no fim sobre um apoio do modelo (força na ponta:
        // 5.7.3.2-b) com 2,5k e 5.7.4.2-b) com 0,33). ℓ_n = 0.
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 6, 0, 0);
        var n3 = model.AddNode(3, 0, 0, -3);
        var n4 = model.AddNode(4, -3, 0, 0);
        var beam = W("W 460 x 52,0");
        Add(model, 1, n1, n2, beam, MemberRole.Beam);
        Add(model, 3, n4, n1, beam, MemberRole.Beam); // a viga continua sobre o pilar (balanço de 3 m)
        Add(model, 2, n3, n1, W("W 250 x 32,7"), MemberRole.Column);
        model.AddSupport(Support.Pinned(n3));
        model.AddSupport(Support.RollerZ(n2));
        Forces Reaction(double r) => new(new()
        {
            [1] = [new(0, 0, 0, r, 0, 0, 0), new(3, 0, 0, 0, 0, 3 * r, 0), new(6, 0, 0, -r, 0, 0, 0)],
            [2] = [new(0, -r, 0, 0, 0, 0, 0), new(3, -r, 0, 0, 0, 0, 0)],
        });
        var s = Codes(beam);
        var k = s.Tf + ((Reacao.Catalogs.Sections.ISection)beam.Section).R;
        double Yielding(double x) => 1.10 * (x == 0 ? 5 : 2.5) * k * 250e3 * s.Tw / 1.10;
        double Crippling(double x) => (x == 0 ? 0.66 : 0.33) * s.Tw * s.Tw / 1.10 * Math.Sqrt(200e6 * 250e3 * s.Tf / s.Tw);

        // 60 kN: a alma passa e as duas pontas mostram 5.7.3 e 5.7.4.
        var light = new SteelMemberDesigner().Check(model, Reaction(60), [1]).Single();
        foreach (var x in new[] { 0.0, 6.0 })
        {
            Assert.Equal(60 / Yielding(x), light.Checks.Single(c => c.Id == "nbr8800.local.escoamento" && c.X == x).Utilization, 6);
            Assert.Equal(60 / Crippling(x), light.Checks.Single(c => c.Id == "nbr8800.local.enrugamento" && c.X == x).Utilization, 6);
        }

        Assert.DoesNotContain(light.Checks, c => c.Id is "nbr8800.local.mesa" or "nbr8800.local.enrijecedor"); // só compressão, sem enrijecedor

        // 300 kN no apoio da ponta: a alma não passa (F_Rd de 5.7.3 e 5.7.4 abaixo de 300); o par de enrijecedores leva a
        // força e a barra atende.
        Assert.True(Yielding(6) < 300 && Crippling(6) < 300);
        var heavy = new SteelMemberDesigner().Check(model, Reaction(300), [1]).Single();
        foreach (var x in new[] { 6.0 })
        {
            Assert.DoesNotContain(heavy.Checks, c => c.Id is "nbr8800.local.escoamento" or "nbr8800.local.enrugamento" && c.X == x);
            var stiffener = heavy.Checks.Single(c => c.Id == "nbr8800.local.enrijecedor" && c.X == x);
            // b_s = b_f/3 − t_w/2 arredondado a 5 mm; t_s = 8 mm, a primeira chapa comercial ≥ max(t_f/2; b_s/16) que passa (6,3 mm dá 1,007).
            Assert.Equal(Nbr8800LocalForces.Stiffener(s, Mr250, 0.050, 0.008, true, 300).Verdict!.Utilization, stiffener.Utilization, 9);
            Assert.True(stiffener.Ok);
        }

        Assert.Contains(heavy.Notes, n => n.Id == "ENRIJECEDOR_NECESSARIO" && n.Message.Contains("50 x 8 mm") && n.Message.Contains("apoio"));
        Assert.True(PendingChecks.IsPending(heavy.Notes.First(n => n.Id == "ENRIJECEDOR_NECESSARIO"))); // "atende com pendência" quando o resto atende
    }

    /// <summary>
    /// U e I de mesas inclinadas num apoio do modelo sob a mesa (força na ponta): o I é verificado por 5.7.3.2-b) e 5.7.4.2-b)
    /// com a espessura média da mesa; o U fica com a pendência. Sem força em mesa nenhuma, o U não tem o que conferir.
    /// </summary>
    [Fact]
    public void I_de_mesas_inclinadas_e_verificado_e_U_so_fica_pendente_com_forca_na_mesa()
    {
        static CatalogProfile First(ProfileShape shape) => ProfileCatalogs.All.SelectMany(c => c.Profiles).First(p => p.Shape == shape && p.Properties.Wx > 100e-6);
        MemberCheckResult Run(CatalogProfile p, bool supported)
        {
            var model = new StructuralModel();
            var (a, b) = (model.AddNode(1, 0, 0, 0), model.AddNode(2, 4, 0, 0));
            Add(model, 1, a, b, p, MemberRole.Beam);
            if (supported)
            {
                model.AddSupport(Support.Pinned(a));
                model.AddSupport(Support.RollerZ(b));
            }

            return new SteelMemberDesigner().Check(model, new Forces(new() { [1] = [new(0, 0, 0, 10, 0, 0, 0), new(2, 0, 0, 0, 0, 10, 0), new(4, 0, 0, -10, 0, 0, 0)] })).Single();
        }

        var ipn = First(ProfileShape.TaperedFlangeI);
        var t = (Reacao.Catalogs.Sections.TaperedISection)ipn.Section;
        var r = Run(ipn, true);
        Assert.DoesNotContain(r.Notes, n => n.Id == PendingChecks.LocalForcesUnchecked);
        Assert.Equal(10 / (1.10 * 2.5 * (t.Tf + t.RootRadius) * 250e3 * t.Tw / 1.10), r.Checks.First(c => c.Id == "nbr8800.local.escoamento").Utilization, 6);
        Assert.Equal(10 / (0.33 * t.Tw * t.Tw / 1.10 * Math.Sqrt(200e6 * 250e3 * t.Tf / t.Tw)), r.Checks.First(c => c.Id == "nbr8800.local.enrugamento").Utilization, 6);

        var u = First(ProfileShape.TaperedFlangeChannel);
        Assert.Contains(Run(u, true).Notes, n => n.Id == PendingChecks.LocalForcesUnchecked);
        var loose = Run(u, false);
        Assert.DoesNotContain(loose.Notes, n => n.Id == PendingChecks.LocalForcesUnchecked);
        Assert.DoesNotContain(loose.Checks, c => c.Id.StartsWith("nbr8800.local.", StringComparison.Ordinal));
    }

    [Fact]
    public void Terca_sobre_a_viga_comprime_a_mesa_de_cima_e_succao_traciona()
    {
        // Terça perpendicular sobre o meio de uma viga dividida no nó: V_z da terça de 20 kN (gravidade) comprime a mesa;
        // na sucção (−15 kN) traciona: 5.7.2 com a força longe da ponta e 5.7.3 com 5k.
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var m = model.AddNode(2, 3, 0, 0);
        var b = model.AddNode(3, 6, 0, 0);
        var p = model.AddNode(4, 3, -3, 0);
        var beam = W("W 460 x 52,0");
        Add(model, 1, a, m, beam, MemberRole.Beam);
        Add(model, 2, m, b, beam, MemberRole.Beam);
        Add(model, 3, p, m, W("W 150 x 13,0"), MemberRole.Purlin);
        // Terça de p (y = −3) até m: no fim, V_z(L) = −20 kN (a terça empurra o nó para baixo: ação +V_z).
        var down = new Forces(new() { [1] = [new(0, 0, 0, 10, 0, 0, 0), new(3, 0, 0, 10, 0, 30, 0)], [2] = [new(0, 0, 0, -10, 0, 30, 0), new(3, 0, 0, -10, 0, 0, 0)], [3] = [new(0, 0, 0, 20, 0, 0, 0), new(3, 0, 0, -20, 0, 0, 0)] });
        var r = new SteelMemberDesigner().Check(model, down, [1]).Single();
        var s = Codes(beam);
        var k = s.Tf + ((Reacao.Catalogs.Sections.ISection)beam.Section).R;
        Assert.Equal(20 / (1.10 * 5 * k * 250e3 * s.Tw / 1.10), r.Checks.Single(c => c.Id == "nbr8800.local.escoamento").Utilization, 6);
        Assert.Contains(r.Checks, c => c.Id == "nbr8800.local.enrugamento");
        Assert.DoesNotContain(r.Checks, c => c.Id == "nbr8800.local.mesa");

        var up = new Forces(new() { [1] = [new(0, 0, 0, -7.5, 0, 0, 0), new(3, 0, 0, -7.5, 0, -22.5, 0)], [2] = [new(0, 0, 0, 7.5, 0, -22.5, 0), new(3, 0, 0, 7.5, 0, 0, 0)], [3] = [new(0, 0, 0, -15, 0, 0, 0), new(3, 0, 0, 15, 0, 0, 0)] });
        var t = new SteelMemberDesigner().Check(model, up, [1]).Single();
        Assert.Equal(15 / (6.25 * s.Tf * s.Tf * 250e3 / 1.10), t.Checks.Single(c => c.Id == "nbr8800.local.mesa").Utilization, 6);
        Assert.DoesNotContain(t.Checks, c => c.Id == "nbr8800.local.enrugamento");
    }

    [Fact]
    public void Joelho_leva_as_mesas_da_viga_ao_pilar_e_ao_painel_salvo_com_ligacao_que_verifica()
    {
        // Pilar W 250 x 32,7 de 4 m com a viga W 460 x 52 chegando ao topo, M = −20 kN·m (tração em cima): F = M/(d − t_f)
        // nas duas mesas do pilar, a força na ponta (5.7.2.3 com metade, 5.7.3.2-b com 2,5k, ℓ_n = t_f da viga), e o
        // painel 5.7.7.1 com V = F.
        var model = new StructuralModel();
        var bottom = model.AddNode(1, 0, 0, 0);
        var top = model.AddNode(2, 0, 0, 4);
        var tip = model.AddNode(3, 6, 0, 4);
        var column = W("W 250 x 32,7");
        var beam = W("W 460 x 52,0");
        Add(model, 1, bottom, top, column, MemberRole.Column);
        Add(model, 2, top, tip, beam, MemberRole.Beam);
        model.AddSupport(Support.Fixed(bottom));
        var forces = new Forces(new()
        {
            [1] = [new(0, -60, 0, 30, 0, 0, 0), new(4, -60, 0, 30, 0, 0, 0)],
            [2] = [new(0, 0, 0, 10, 0, -20, 0), new(6, 0, 0, -10, 0, 0, 0)],
        });

        var r = new SteelMemberDesigner().Check(model, forces, [1]).Single();

        var c = Codes(column);
        var bi = (Reacao.Catalogs.Sections.ISection)beam.Section;
        var f = 20 / (bi.D - bi.Tf);
        Assert.Equal(f / (6.25 * c.Tf * c.Tf * 250e3 / 1.10 * 0.5), r.Checks.Single(x => x.Id == "nbr8800.local.mesa").Utilization, 6);
        var k = c.Tf + ((Reacao.Catalogs.Sections.ISection)column.Section).R;
        Assert.Equal(f / (1.10 * (2.5 * k + bi.Tf) * 250e3 * c.Tw / 1.10), r.Checks.Where(x => x.Id == "nbr8800.local.escoamento").Max(x => x.Utilization), 6);
        Assert.Equal(f / Nbr8800LocalForces.PanelZone(c, Mr250, -60).Value, r.Checks.Single(x => x.Id == "nbr8800.local.painel").Utilization, 6);
        Assert.DoesNotContain(r.Checks, x => x.Id == "nbr8800.local.flambagemlateral");

        // Com a chapa estendida modelada na mesa do pilar, a ligação verifica a alma e o painel (frente Ligações).
        model.Connections = [new GenericConnection(1, 2, 1, 2, SupportFace.ColumnFlange, []) { Template = "ExtendedEndPlate" }];
        var linked = new SteelMemberDesigner().Check(model, forces, [1]).Single();
        Assert.DoesNotContain(linked.Checks, x => x.Id.StartsWith("nbr8800.local.", StringComparison.Ordinal));
        Assert.Contains(linked.Notes, n => n.Id == "FORCAS_LOCALIZADAS_NA_LIGACAO");
    }

    [Fact]
    public void Viga_continua_sobre_o_topo_do_pilar_nao_carrega_as_mesas_do_pilar_e_par_que_falha_pede_enrijecedor()
    {
        // Pilar W 310 x 38,7 de 10 m terminando no nó, com a viga W 460 x 52 contínua por cima (duas barras alinhadas):
        // os momentos ficam na viga, que verifica a reação do pilar sob ela (5.7.3, 5.7.4). Pilar do meio do galpão de
        // duas naves (achado do Catálogo).
        var model = new StructuralModel();
        var bottom = model.AddNode(1, 0, 0, 0);
        var top = model.AddNode(2, 0, 0, 10);
        var left = model.AddNode(3, -6, 0, 10);
        var right = model.AddNode(4, 6, 0, 10);
        var column = W("W 310 x 38,7");
        var beam = W("W 460 x 52,0");
        Add(model, 1, bottom, top, column, MemberRole.Column);
        Add(model, 2, left, top, beam, MemberRole.Beam);
        Add(model, 3, top, right, beam, MemberRole.Beam);
        model.AddSupport(Support.Pinned(bottom));
        var forces = new Forces(new()
        {
            [1] = [new(0, -200, 0, 0, 0, 0, 0), new(10, -200, 0, 0, 0, 0, 0)],
            [2] = [new(0, 0, 0, 60, 0, 0, 0), new(6, 0, 0, -100, 0, -250, 0)],
            [3] = [new(0, 0, 0, 100, 0, -250, 0), new(6, 0, 0, -60, 0, 0, 0)],
        });

        var r = new SteelMemberDesigner().Check(model, forces, [1]).Single();
        Assert.DoesNotContain(r.Checks, x => x.Id.StartsWith("nbr8800.local.", StringComparison.Ordinal));

        // Pilar que continua acima do nó, com as vigas chegando às duas mesas: o par de compressões nas mesas (5.7.6)
        // passa do F_Rd = 24·t_w³·√(E·f_y)/(γ_a1·h) e vira o par de enrijecedores (5.7.9), como as forças numa mesa.
        var above = model.AddNode(5, 0, 0, 14);
        Add(model, 4, top, above, column, MemberRole.Column);
        var through = new SteelMemberDesigner().Check(model, new Forces(new()
        {
            [1] = [new(0, -200, 0, 0, 0, 0, 0), new(10, -200, 0, 0, 0, 0, 0)],
            [2] = [new(0, 0, 0, 60, 0, 0, 0), new(6, 0, 0, -100, 0, -60, 0)],
            [3] = [new(0, 0, 0, 100, 0, -60, 0), new(6, 0, 0, -60, 0, 0, 0)],
            [4] = [new(0, -100, 0, 0, 0, 0, 0), new(4, -100, 0, 0, 0, 0, 0)],
        }), [1]).Single();
        var c = Codes(column);
        var bi = (Reacao.Catalogs.Sections.ISection)beam.Section;
        var f = 60 / (bi.D - bi.Tf);
        var frd = 24 * Math.Pow(c.Tw, 3) * Math.Sqrt(200e6 * 250e3) / (1.10 * c.H);
        Assert.True(f > frd);
        Assert.DoesNotContain(through.Checks, x => x.Id == "nbr8800.local.compressao");
        Assert.Contains(through.Checks, x => x.Id == "nbr8800.local.enrijecedor");
        Assert.Contains(through.Notes, n => n.Id == "ENRIJECEDOR_NECESSARIO" && n.Message.Contains("vigas dos dois lados", StringComparison.Ordinal));

        // Par já modelado na ligação, nas duas mesas da viga (a de cima na continuação do pilar, posição negativa): vale ele,
        // N_c,Rd de 5.7.9 com a largura até a borda da mesa, e a barra deixa de pedir outro. Um só nível não basta.
        IReadOnlyList<MemberCheckResult> With(params double[] positions)
        {
            model.Connections = [new GenericConnection(1, 2, 1, 3, SupportFace.ColumnFlange,
                [.. positions.Select((p, i) => new StiffenerOperation(i + 1, 1, p, 0.0125, 0.015, "ASTM A36", PartSide.Front, true))])];
            return new SteelMemberDesigner().Check(model, new Forces(new()
            {
                [1] = [new(0, -200, 0, 0, 0, 0, 0), new(10, -200, 0, 0, 0, 0, 0)],
                [2] = [new(0, 0, 0, 60, 0, 0, 0), new(6, 0, 0, -100, 0, -60, 0)],
                [3] = [new(0, 0, 0, 100, 0, -60, 0), new(6, 0, 0, -60, 0, 0, 0)],
                [4] = [new(0, -100, 0, 0, 0, 0, 0), new(4, -100, 0, 0, 0, 0, 0)],
            }), [1, 4]);
        }

        var level = (bi.D - bi.Tf) / 2;
        Assert.All(With(level, -level), m =>
        {
            Assert.DoesNotContain(m.Notes, n => n.Id == "ENRIJECEDOR_NECESSARIO");
            var own = m.Checks.Where(x => x.Id == "nbr8800.local.enrijecedor").ToList();
            Assert.NotEmpty(own);
            Assert.All(own, x => Assert.Equal(f / Nbr8800LocalForces.Stiffener(c, Mr250, (c.Bf - c.Tw) / 2, 0.0125, false).Value, x.Utilization, 6));
        });
        Assert.All(With(level), m => Assert.Contains(m.Notes, n => n.Id == "ENRIJECEDOR_NECESSARIO"));
    }

    /// <summary>
    /// Carga concentrada no vão (NBR 8800:2024, 5.7): W 460 x 52 biapoiada de 6 m com P = 150 kN a 2 m do início, longe
    /// das pontas (x ≥ d): F_Sd é o salto do cortante na carga (2P/3 − (−P/3) = P), contra 5.7.3.2-a) com 5k e
    /// 5.7.4.2-a) com 0,66, ℓ_n = 0. Sem os esforços numa posição qualquer, fica a nota de não verificada.
    /// </summary>
    [Fact]
    public void Carga_concentrada_no_vao_verifica_a_alma_pelo_salto_do_cortante()
    {
        const double p = 150, a = 2, l = 6;
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, l, 0, 0);
        var beam = W("W 460 x 52,0");
        var member = Add(model, 1, n1, n2, beam, MemberRole.Beam);
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.RollerZ(n2));
        var q = model.AddLoadCase(new LoadCase("Q") { Nature = LoadNature.Variable });
        q.Add(new MemberPointLoad(member, LoadDirection.GlobalZ, -p, a));
        var (ra, rb) = (p * (l - a) / l, p * a / l);
        SectionForces At(double x) => x < a ? new(x, 0, 0, ra, 0, ra * x, 0) : new(x, 0, 0, -rb, 0, rb * (l - x), 0);
        var stations = new Dictionary<int, SectionForces[]> { [1] = [At(0), At(a - 1e-9), At(a), At(l)] };
        var s = Codes(beam);
        var k = s.Tf + ((Reacao.Catalogs.Sections.ISection)beam.Section).R;
        var yielding = 1.10 * 5 * k * 250e3 * s.Tw / 1.10;
        var crippling = 0.66 * s.Tw * s.Tw / 1.10 * Math.Sqrt(200e6 * 250e3 * s.Tf / s.Tw);

        var r = new SteelMemberDesigner().Check(model, new Forces(stations) { At = At }, [1]).Single();
        Assert.Equal(p / yielding, r.Checks.Single(c => c.Id == "nbr8800.local.escoamento" && Math.Abs(c.X - a) < 1e-9).Utilization, 6);
        Assert.Equal(p / crippling, r.Checks.Single(c => c.Id == "nbr8800.local.enrugamento" && Math.Abs(c.X - a) < 1e-9).Utilization, 6);
        Assert.DoesNotContain(r.Notes, n => n.Id == "FORCAS_LOCALIZADAS_NAO_VERIFICADAS");

        var blind = new SteelMemberDesigner().Check(model, new Forces(stations), [1]).Single();
        Assert.DoesNotContain(blind.Checks, c => c.Id.StartsWith("nbr8800.local", StringComparison.Ordinal) && Math.Abs(c.X - a) < 1e-9);
        Assert.Contains(blind.Notes, n => n.Id == "FORCAS_LOCALIZADAS_NAO_VERIFICADAS");
        // Carga concentrada no vão sem as forças localizadas verificadas: pendência, não "atende".
        Assert.True(PendingChecks.IsPending(blind.Notes.Single(n => n.Id == "FORCAS_LOCALIZADAS_NAO_VERIFICADAS")));
    }
}
