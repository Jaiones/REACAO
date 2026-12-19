using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Assistant;

public static partial class AssistantReports
{
    /// <summary>
    /// As ligações de aço do modelo (formato 18, ADR 0242), com as medidas em mm e as barras ligadas. Só leitura.
    /// </summary>
    // shortcut: só os dados; o resultado das verificações entra quando o Reacao.Connections tiver o ponto de entrada no nível do modelo.
    public static ConnectionReport Connections(ModelDocument document, string source)
    {
        static double Mm(double m) => Math.Round(m * 1000, 3);
        static BoltInfo Bolts(BoltGroup b) => new(b.Count, b.Grade, Mm(b.Diameter), b.Rows, b.Columns, Mm(b.Pitch), Mm(b.Gauge), Mm(b.EdgeDistance), Mm(b.EndDistance));
        static string Weld(FilletWeld w) => $"filete {Mm(w.Leg)} mm × {Mm(w.Length)} mm, f_w {w.ElectrodeStrength / 1000:0.#} MPa";
        static string Plate(ConnectionPlate p) => $"{Mm(p.Thickness)} × {Mm(p.Width)} × {Mm(p.Height)} mm, {p.Steel}";

        var rows = document.Connections.OrderBy(c => c.Id).Select(c =>
        {
            var face = c.Face switch { SupportFace.ColumnFlange => "mesa do pilar", SupportFace.ColumnWeb => "alma do pilar", _ => "alma da viga" };
            return c switch
            {
                ShearPlateConnection s => new ConnectionInfo(c.Id, "chapa de cisalhamento", c.Node, c.SupportingMember, c.SupportedMember, face,
                    Plate(s.Plate), null, [Bolts(s.Bolts)], [Weld(s.Weld)]),
                DoubleAngleConnection a => new ConnectionInfo(c.Id, "cantoneiras duplas", c.Node, c.SupportingMember, c.SupportedMember, face, null,
                    $"{Mm(a.Angles.LegOnBeam)} × {Mm(a.Angles.LegOnSupport)} × {Mm(a.Angles.Thickness)} mm, {Mm(a.Angles.Length)} mm, {a.Angles.Steel}",
                    [Bolts(a.BeamBolts), Bolts(a.SupportBolts)], []),
                EndPlateConnection e => new ConnectionInfo(c.Id, "chapa de extremidade", c.Node, c.SupportingMember, c.SupportedMember, face,
                    Plate(e.Plate), null, [Bolts(e.Bolts)], [Weld(e.FlangeWeld), Weld(e.WebWeld)]),
                _ => new ConnectionInfo(c.Id, c.GetType().Name, c.Node, c.SupportingMember, c.SupportedMember, face, null, null, [], []),
            };
        }).ToList();
        return new ConnectionReport(source, rows,
            "Verificação das ligações ainda não disponível pelo assistente: só os dados gravados no modelo.");
    }
}

/// <summary>Grupo de parafusos (mm). Nas cantoneiras, o primeiro grupo é o da viga e o segundo o do apoio.</summary>
public sealed record BoltInfo(int Quantidade, string Material, double Diametro, int Linhas, int Colunas, double Espacamento, double Gabarito,
    double Borda, double Extremidade);

/// <summary>Uma ligação: tipo, nó, barra que apoia, barra apoiada, face e as peças.</summary>
public sealed record ConnectionInfo(int Ligacao, string Tipo, int No, int Apoio, int Apoiada, string Face, string? Chapa, string? Cantoneiras,
    IReadOnlyList<BoltInfo> Parafusos, IReadOnlyList<string> Soldas);

/// <summary>As ligações do modelo.</summary>
public sealed record ConnectionReport(string Arquivo, IReadOnlyList<ConnectionInfo> Ligacoes, string Aviso);
