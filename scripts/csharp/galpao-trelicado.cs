#:project ../../src/Reacao.Editor/Reacao.Editor.csproj
#:project ../../src/Reacao.Solver/Reacao.Solver.csproj
#:property PublishAot=false

// Galpão todo treliçado, só o conceito em barras (pilares e tesouras treliçados, terças), gravado num .reacao novo.
// Uso, na pasta do repositório:  dotnet run scripts/csharp/galpao-trelicado.cs -- C:\caminho\galpao.reacao
// Sem cargas, sem contraventamento e com seções provisórias: é geometria para avaliar o conceito.

using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Core.Validation;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Reacao.Solver;

if (args.Length != 1)
{
    Console.Error.WriteLine("Uso: dotnet run scripts/csharp/galpao-trelicado.cs -- <arquivo-novo.reacao>");
    return 1;
}

var output = Path.GetFullPath(args[0]);
if (File.Exists(output))
{
    Console.Error.WriteLine($"O arquivo {output} já existe; escolha outro nome.");
    return 1;
}

// Medidas (m). X = vão, Y = comprimento, Z = altura.
const double Span = 15, Length = 30, Bay = 5;   // pórticos a cada 5 m
const double Eave = 6;                          // pé-direito até o banzo inferior
const double ColumnWidth = 0.6;                 // entre os banzos do pilar
const double TrussDepth = 0.75;                 // banzo superior acima do topo do pilar
const double Slope = 0.10;                      // duas águas, 10%
const int ColumnPanels = 10;                    // painéis de 0,6 m no pilar
const int Panels = 6;                           // 7,5 m / 6 = 1,25 m em planta (1,256 m na água): terças a menos de 1,5 m

// Seções provisórias, só para o modelo existir; o dimensionamento troca.
var chord = ProfileCatalogs.FindAll("U 152 x 12,2").First().ToCoreSection();
var web = ProfileCatalogs.FindAll("L 50,80 x 4,76").First().ToCoreSection();
var steel = SteelGrades.Find("MR250")!.ToCoreMaterial();

var document = ModelDocument.Empty();
var bases = new List<Vec3>();

void Bar(Vec3 a, Vec3 b, MemberRole role, bool truss = false) =>
    document = DrawEdits.AddMember(a, b, truss ? web : chord, steel, truss ? MemberKind.Truss : MemberKind.Frame, role).Apply(document);

double Top(double x) => Eave + TrussDepth + Slope * x;             // banzo superior
double Bottom(double x) => Eave + Slope * (x - ColumnWidth);       // banzo inferior, paralelo

for (var y = 0.0; y <= Length + 1e-9; y += Bay)
{
    foreach (var mirror in new[] { false, true })
    {
        // Meio pórtico lançado da esquerda; o outro lado é o espelho em X.
        Vec3 P(double x, double z) => new(mirror ? Span - x : x, y, z);
        var dz = Eave / ColumnPanels;

        // Pilar treliçado: dois banzos contínuos, travessas e diagonais em zigue-zague.
        for (var i = 0; i < ColumnPanels; i++)
        {
            double z0 = i * dz, z1 = (i + 1) * dz;
            Bar(P(0, z0), P(0, z1), MemberRole.Column);
            Bar(P(ColumnWidth, z0), P(ColumnWidth, z1), MemberRole.Column);
            Bar(P(0, z1), P(ColumnWidth, z1), MemberRole.Brace, truss: true);
            if (i % 2 == 0)
                Bar(P(0, z0), P(ColumnWidth, z1), MemberRole.Brace, truss: true);
            else
                Bar(P(ColumnWidth, z0), P(0, z1), MemberRole.Brace, truss: true);
        }
        bases.Add(P(0, 0));
        bases.Add(P(ColumnWidth, 0));

        // Nó do pórtico: os banzos do pilar sobem até o banzo superior da tesoura.
        Bar(P(0, Eave), P(0, Top(0)), MemberRole.Column);
        Bar(P(ColumnWidth, Eave), P(ColumnWidth, Top(ColumnWidth)), MemberRole.Column);
        Bar(P(0, Top(0)), P(ColumnWidth, Eave), MemberRole.Brace, truss: true);
        Bar(P(0, Top(0)), P(ColumnWidth, Top(ColumnWidth)), MemberRole.Beam);

        // Meia tesoura: banzos paralelos, montantes e diagonais descendo para o meio do vão.
        var xs = new List<double> { ColumnWidth };
        for (var i = 1; i <= Panels; i++)
            xs.Add(i * Span / 2 / Panels);
        for (var i = 0; i + 1 < xs.Count; i++)
        {
            double x0 = xs[i], x1 = xs[i + 1];
            Bar(P(x0, Top(x0)), P(x1, Top(x1)), MemberRole.Beam);
            Bar(P(x0, Bottom(x0)), P(x1, Bottom(x1)), MemberRole.Beam);
            Bar(P(x1, Bottom(x1)), P(x1, Top(x1)), MemberRole.Brace, truss: true);   // a da cumeeira repete no espelho e não duplica
            Bar(P(x0, Top(x0)), P(x1, Bottom(x1)), MemberRole.Brace, truss: true);
        }
    }

    // Terças do vão anterior, nos nós do banzo superior (beiral, cada 1,25 m e cumeeira).
    if (y > 0)
        for (var i = 0; i <= 2 * Panels; i++)
        {
            var x = i * Span / 2 / Panels;
            var z = Top(Math.Min(x, Span - x));
            Bar(new Vec3(x, y - Bay, z), new Vec3(x, y, z), MemberRole.Purlin);
        }
}

var baseIds = bases.Select(p => DrawEdits.NodeAt(document, p)!.Id).ToArray();
document = DrawEdits.SetSupports(baseIds, SupportType.Pinned).Apply(document);

// Conferência por conta fechada (ADR 0094): 7 pórticos de 135 barras e 70 nós, 13 linhas de terça em 6 vãos.
var frames = (int)Math.Round(Length / Bay) + 1;
if (document.Members.Count != frames * 135 + 13 * (frames - 1) || document.Nodes.Count != frames * 70 || document.Supports.Count != frames * 4)
    throw new InvalidOperationException($"Contagem inesperada: {document.Members.Count} barras, {document.Nodes.Count} nós, {document.Supports.Count} apoios.");

// O solver precisa resolver o peso próprio: pega nó solto ou mecanismo antes de o arquivo sair.
var model = ModelBridge.ToModel(document);
var errors = ModelValidator.Validate(model).Where(i => i.Severity == IssueSeverity.Error).ToList();
if (errors.Count > 0)
    throw new InvalidOperationException(string.Join(Environment.NewLine, errors.Select(e => e.Message)));
var result = LinearStaticAnalysis.Run(model, new LoadCase("peso próprio", includeSelfWeight: true));
if (!result.Equilibrium.IsSatisfied(1e-6))
    throw new InvalidOperationException("O peso próprio não fechou o equilíbrio: há mecanismo no modelo.");

ModelFile.Save(model, output);
Console.WriteLine($"{document.Members.Count} barras, {document.Nodes.Count} nós e {document.Supports.Count} apoios gravados em {output}");
Console.WriteLine($"Peso próprio: flecha máxima {result.Displacements.Max(d => Math.Abs(d.Uz)) * 1000:F1} mm, deslocamento máximo em Y {result.Displacements.Max(d => Math.Abs(d.Uy)) * 1000:F2} mm, reação vertical total {result.Reactions.Sum(r => r.Fz):F1} kN");
return 0;
