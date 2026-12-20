namespace Reacao.Core.Model;

/// <summary>Plano de uma peça nos eixos locais da barra de referência (8.5, ADR 0160 revisada).</summary>
public enum PartPlane
{
    /// <summary>Plano x–y local (normal em z): a chapa deita ao longo da barra.</summary>
    XY,

    /// <summary>Plano x–z local (normal em y): a chapa fica no plano da alma do perfil em pé.</summary>
    XZ,

    /// <summary>Plano y–z local (normal em x): a chapa corta a barra, como chapa de extremidade ou de base.</summary>
    YZ,
}

/// <summary>
/// Onde fica uma peça ou operação: nos eixos locais da barra <paramref name="Member"/>, com x medido a partir do nó da
/// ligação para dentro da barra (m).
/// </summary>
/// <param name="Member">Barra de referência.</param>
/// <param name="X">Ao longo da barra, a partir do nó.</param>
/// <param name="Y">No y local.</param>
/// <param name="Z">No z local.</param>
/// <param name="Plane">Plano da peça.</param>
/// <param name="Rotation">Giro no próprio plano (rad), em torno da normal.</param>
public sealed record PartPlacement(int Member, double X, double Y, double Z, PartPlane Plane, double Rotation = 0);

/// <summary>Uma operação da ligação genérica, aplicada na ordem da lista.</summary>
/// <param name="Id">Número, único na ligação.</param>
public abstract record ConnectionOperation(int Id);

/// <summary>
/// Chapa (ou enrijecedor) de contorno poligonal, nas coordenadas (u, v) do seu plano (m), com espessura para o lado
/// positivo da normal.
/// </summary>
public sealed record PlateOperation(int Id, IReadOnlyList<(double U, double V)> Outline, double Thickness, string Steel, PartPlacement At)
    : ConnectionOperation(Id);

/// <summary>Grupo de parafusos perpendicular ao plano de <paramref name="At"/>, atravessando as peças listadas.</summary>
public sealed record BoltOperation(int Id, BoltGroup Layout, PartPlacement At, IReadOnlyList<int> Parts) : ConnectionOperation(Id);

/// <summary>Solda de filete da peça <paramref name="Part"/> na peça ou barra <paramref name="Target"/>.</summary>
/// <param name="Id">Número.</param>
/// <param name="Part">Peça soldada (número de uma <see cref="PlateOperation"/>).</param>
/// <param name="Target">Peça ou barra onde a peça é soldada.</param>
/// <param name="TargetIsMember">O alvo é uma barra do modelo.</param>
/// <param name="Weld">O cordão.</param>
public sealed record WeldOperation(int Id, int Part, int Target, bool TargetIsMember, FilletWeld Weld) : ConnectionOperation(Id);

/// <summary>Furo de diâmetro <paramref name="Diameter"/> (m) na chapa <paramref name="Part"/>, no ponto (u, v) do plano dela.</summary>
public sealed record HoleOperation(int Id, int Part, double U, double V, double Diameter) : ConnectionOperation(Id);

/// <summary>Chumbadores (formato 23): grupo perpendicular ao plano de <paramref name="At"/>, atravessando as peças, com o comprimento de ancoragem no concreto (m).</summary>
public sealed record AnchorOperation(int Id, BoltGroup Layout, PartPlacement At, IReadOnlyList<int> Parts, double Embedment) : ConnectionOperation(Id);

/// <summary>Recorte da mesa de cima (<paramref name="Top"/>) ou de baixo da barra, junto ao nó: comprimento e altura (m).</summary>
public sealed record CopeOperation(int Id, int Member, double Length, double Depth, bool Top) : ConnectionOperation(Id);

/// <summary>Corte reto da barra a <paramref name="Distance"/> do nó (m): o trecho entre o nó e o corte sai.</summary>
public sealed record CutOperation(int Id, int Member, double Distance) : ConnectionOperation(Id);

/// <summary>
/// Ligação genérica (8.5): as barras que chegam ao nó e a lista ordenada de operações. Os modelos prontos (chapa de
/// cisalhamento, cantoneiras, chapa de extremidade) geram estas operações. No arquivo desde o formato 20 (ADR 0244).
/// </summary>
public sealed record GenericConnection : SteelConnection
{
    /// <summary>Cria a ligação, conferindo as referências das operações.</summary>
    public GenericConnection(int id, int node, int supportingMember, int supportedMember, SupportFace face, IReadOnlyList<ConnectionOperation> operations)
        : base(id, node, supportingMember, supportedMember, face)
    {
        ArgumentNullException.ThrowIfNull(operations);
        var members = new HashSet<int> { supportingMember, supportedMember };
        members.Remove(0); // apoio na fundação (base como genérica): peças só no pilar
        var seen = new HashSet<int>();
        var plates = new HashSet<int>();
        foreach (var op in operations)
        {
            string Where() => $"Ligação {id}, operação {op.Id}";
            if (!seen.Add(op.Id))
            {
                throw new ArgumentException($"{Where()}: número repetido.");
            }

            switch (op)
            {
                case PlateOperation p:
                    Placement(p.At, Where());
                    if (p.Outline.Count < 3 || !(p.Thickness > 0) || string.IsNullOrWhiteSpace(p.Steel))
                    {
                        throw new ArgumentException($"{Where()}: chapa precisa de três vértices, espessura positiva e aço.");
                    }

                    plates.Add(p.Id);
                    break;
                case BoltOperation b:
                    Placement(b.At, Where());
                    if (b.Parts.Count == 0 || b.Parts.Any(x => !plates.Contains(x) && !members.Contains(x)))
                    {
                        throw new ArgumentException($"{Where()}: os parafusos precisam atravessar peças já criadas ou as barras da ligação.");
                    }

                    if (b.Layout.Rows < 1 || b.Layout.Columns < 1 || !(b.Layout.Diameter > 0))
                    {
                        throw new ArgumentException($"{Where()}: grupo de parafusos sem linhas, colunas ou diâmetro.");
                    }

                    break;
                case WeldOperation w:
                    if (!plates.Contains(w.Part) || (w.TargetIsMember ? !members.Contains(w.Target) : !plates.Contains(w.Target)))
                    {
                        throw new ArgumentException($"{Where()}: a solda precisa ligar uma peça já criada a outra peça ou a uma barra da ligação.");
                    }

                    break;
                case HoleOperation h:
                    if (!plates.Contains(h.Part) || !(h.Diameter > 0) || !double.IsFinite(h.U) || !double.IsFinite(h.V))
                    {
                        throw new ArgumentException($"{Where()}: o furo precisa de uma chapa já criada e diâmetro positivo.");
                    }

                    break;
                case AnchorOperation a:
                    Placement(a.At, Where());
                    if (a.Parts.Count == 0 || a.Parts.Any(x => !plates.Contains(x) && !members.Contains(x)))
                    {
                        throw new ArgumentException($"{Where()}: os chumbadores precisam atravessar peças já criadas ou as barras da ligação.");
                    }

                    if (a.Layout.Rows < 1 || a.Layout.Columns < 1 || !(a.Layout.Diameter > 0) || !(a.Embedment > 0))
                    {
                        throw new ArgumentException($"{Where()}: chumbadores sem linhas, colunas, diâmetro ou ancoragem.");
                    }

                    break;
                case CopeOperation r:
                    if (!members.Contains(r.Member) || !(r.Length > 0) || !(r.Depth > 0))
                    {
                        throw new ArgumentException($"{Where()}: recorte fora das barras da ligação ou sem comprimento e altura.");
                    }

                    break;
                case CutOperation c:
                    if (!members.Contains(c.Member) || !(c.Distance >= 0))
                    {
                        throw new ArgumentException($"{Where()}: corte fora das barras da ligação ou com distância negativa.");
                    }

                    break;
            }
        }

        Operations = operations;

        void Placement(PartPlacement at, string where)
        {
            if (!members.Contains(at.Member))
            {
                throw new ArgumentException($"{where}: a barra {at.Member} não é da ligação.");
            }
        }
    }

    /// <summary>As operações, na ordem em que se aplicam.</summary>
    public IReadOnlyList<ConnectionOperation> Operations { get; }

    /// <summary>A ligação com a operação acrescentada no fim.</summary>
    public GenericConnection With(ConnectionOperation op) =>
        new(Id, Node, SupportingMember, SupportedMember, Face, Operations.Append(op).ToList());

    /// <summary>
    /// A ligação sem a operação <paramref name="id"/>. Recusa (pelo construtor) se outra operação depende dela.
    /// </summary>
    public GenericConnection Without(int id) =>
        new(Id, Node, SupportingMember, SupportedMember, Face, Operations.Where(o => o.Id != id).ToList());
}
