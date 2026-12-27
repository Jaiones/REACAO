using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Sections;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Solver.Tests;
using Xunit.Abstractions;

namespace Reacao.Exercicios.Tests;

/// <summary>
/// Flecha de serviço de vigas de aço e de madeira contra exemplos de livro, com a seção do catálogo e pelo caminho do usuário.
/// Os livros contam só a flexão, e as seções do catálogo também: nenhuma traz área de cisalhamento (docs/limitacoes.md).
/// </summary>
public sealed class FlechaVigasTests(ITestOutputHelper output)
{
    private void Near(string item, double published, double actual, double tolerance)
    {
        output.WriteLine($"{item} | publicado {published:G5} | Reação {actual:G5} | {(actual / published - 1) * 100:+0.00;-0.00;0}%");
        Assert.InRange(actual, published * (1 - tolerance), published * (1 + tolerance));
    }

    private static Section W360x44() =>
        ProfileCatalogs.Gerdau.TryFind("W 360 x 44,6", out var p) ? p.ToCoreSection() : throw new InvalidOperationException("W 360 x 44,6 fora do catálogo.");

    // Viga biapoiada no eixo X com um nó no meio; devolve o deslocamento do meio (y, z) na combinação de todos os casos.
    private static (double Y, double Z) Middle(double length, Section section, Material material, params (LoadDirection Direction, double Line, double Point)[] loads)
    {
        var m = new StructuralModel();
        var (a, c, b) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, length / 2, 0, 0), m.AddNode(3, length, 0, 0));
        m.AddSupport(new Support(a, [true, true, true, true, false, false]));
        m.AddSupport(new Support(b, [false, true, true, true, false, false]));
        var bars = new[] { new Member(1, a, c, section, material), new Member(2, c, b, section, material) };
        foreach (var bar in bars)
            m.AddMember(bar);
        var q = new LoadCase("Serviço");
        foreach (var (direction, line, point) in loads)
        {
            foreach (var bar in bars)
                q.Add(new MemberUniformLoad(bar, direction, -line));
            q.Add(new NodalLoad(c, Fy: direction == LoadDirection.GlobalY ? -point : 0, Fz: direction == LoadDirection.GlobalZ ? -point : 0));
        }

        var u = LinearStaticAnalysis.Run(m, q).Displacement(2);
        return (-u.Uy, -u.Uz);
    }

    /// <summary>W. Pfeil e M. Pfeil, <i>Estruturas de Aço: Dimensionamento Prático</i>, 8. ed., LTC, 2009, Problema 6.5.4 (p. 188 e 189), NBR 8800:2008.</summary>
    [Fact]
    public void Pfeil_6_5_4_viga_secundaria_W360x44()
    {
        const double L = 7.5, q = 15.1, book = 2.54;
        var steel = new Material("aço", 200e6, 0, 77e6);
        // O livro é Euler-Bernoulli; o programa soma a cortante da alma no perfil de catálogo (Timoshenko, escolha do João
        // em 26/12/2026): q·L²/(8·G·As), com As do catálogo, uns 0,06 cm aqui (Gere, Mecânica dos Materiais, cap. 9).
        var shear = q * L * L / (8 * steel.ShearModulus * (ProfileCatalogs.Gerdau.TryFind("W 360 x 44,6", out var p) ? p.ToCoreSection(shearDeformation: true).ShearAreaZ : double.NaN));
        Near("Pfeil 6.5.4 | flecha (cm)", book, (Middle(L, W360x44(), steel, (LoadDirection.GlobalZ, q, 0)).Z - shear) * 100, 0.005);
    }

    /// <summary>
    /// C. Calil Junior e J. C. Molina (ed.), <i>Coberturas em Estruturas de Madeira: Exemplos de Cálculo</i>, Pini, 2010, item
    /// 2.2.2.8: terça 6 × 12 cm de 3,25 m em flexão oblíqua, NBR 7190:1997 (Ec,ef = 1092 kN/cm², ψ2 = 0,2 na carga de 1 kN).
    /// </summary>
    [Fact]
    public void Calil_terca_em_flexao_obliqua()
    {
        const double L = 3.25, g = 0.37, person = 0.2 * 1.0;
        var (cos, sin) = (Math.Cos(Math.PI / 12), Math.Sin(Math.PI / 12));
        var section = new RectangleSection(0.06, 0.12).ToCoreSection();
        var wood = new Material("C40", 10.92e6, 0, 0.546e6);
        var u = Middle(L, section, wood, (LoadDirection.GlobalZ, g * cos, person * cos), (LoadDirection.GlobalY, g * sin, person * sin));
        Near("Calil e Molina 2.2.2.8 | flecha no eixo forte (cm)", 0.70, u.Z * 100, 0.01);
        Near("Calil e Molina 2.2.2.8 | flecha no eixo fraco (cm)", 0.75, u.Y * 100, 0.01);
    }

    /// <summary>
    /// O que o projeto novo soma ao exercício: o peso próprio fica num caso só dele, e o caso do exercício não muda; na
    /// combinação, os dois somam. Viga do Pfeil com o caso "Peso próprio" que todo projeto novo traz.
    /// </summary>
    [Fact]
    public void Peso_proprio_do_projeto_novo_fica_no_caso_dele()
    {
        const double L = 7.5, q = 15.1;
        var section = W360x44();
        var steel = Reacao.Catalogs.Materials.SteelGrades.A572Grade50.ToCoreMaterial();
        var m = new StructuralModel();
        var (a, b) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, L, 0, 0));
        m.AddSupport(new Support(a, [true, true, true, true, false, false]));
        m.AddSupport(new Support(b, [false, true, true, true, false, false]));
        var bar = new Member(1, a, b, section, steel);
        m.AddMember(bar);
        var (self, load) = (new LoadCase("Peso próprio", includeSelfWeight: true), new LoadCase("Q").Add(new MemberUniformLoad(bar, LoadDirection.GlobalZ, -q)));
        m.AddLoadCase(self);
        m.AddLoadCase(load);
        m.AddCombination(new LoadCombination("Soma", [(self, 1), (load, 1)]) { Kind = CombinationKind.ServiceRare });
        var set = LinearStaticAnalysis.Calculate(ModelBridge.FromModel(m));
        double Moment(string name) => Math.Abs(set.States.Single(s => s.Name == name).State!.InternalForcesAt(1, L / 2).My);
        var weight = section.Area * steel.UnitWeight;
        Near("Projeto novo, viga de 7,5 m | M no caso da carga, q·L²/8 (kN·m)", q * L * L / 8, Moment("Q"), 1e-6);
        Near("Projeto novo, viga de 7,5 m | M na combinação com o peso próprio (kN·m)", (q + weight) * L * L / 8, Moment("Soma"), 1e-6);
        Assert.InRange(weight, 0.43, 0.46);
    }
}
