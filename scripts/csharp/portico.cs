#:project ../../src/Reacao.Editor/Reacao.Editor.csproj
#:property PublishAot=false

// Exemplo de script em C# (ADR 0094): gera um pórtico plano com o gerador do Editor e grava um arquivo .reacao novo.
// O PublishAot=false acima é preciso: o arquivo .reacao é gravado com JSON por reflexão.
// Uso, na pasta do repositório:  dotnet run scripts/csharp/portico.cs -- C:\caminho\portico.reacao
// O script é do usuário e grava um arquivo novo; não toca no modelo aberto no aplicativo nem sobrescreve arquivo.
// Para mexer no modelo aberto, use propostas (AssistantChannel), que passam pela aprovação na tela.

using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Core.IO;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;

if (args.Length != 1)
{
    Console.Error.WriteLine("Uso: dotnet run scripts/csharp/portico.cs -- <arquivo-novo.reacao>");
    return 1;
}

var output = Path.GetFullPath(args[0]);
if (File.Exists(output))
{
    Console.Error.WriteLine($"O arquivo {output} já existe; escolha outro nome.");
    return 1;
}

// Medidas do pórtico (m): vãos ao longo de X e alturas dos pavimentos.
double[] spans = [6.0, 6.0, 5.0];
double[] heights = [3.5, 3.0];

var column = ProfileCatalogs.FindAll("W 200 x 26,6").First().ToCoreSection();
var beam = ProfileCatalogs.FindAll("W 250 x 32,7").First().ToCoreSection();
var steel = SteelGrades.Find("MR250")!.ToCoreMaterial();

var frame = GeneratorEdits.PlaneFrame(new Vec3(0, 0, 0), spans, heights, alongY: false, column, beam, steel, SupportType.Fixed);
var document = frame.Apply(ModelDocument.Empty());

ModelFile.Save(ModelBridge.ToModel(document), output);
Console.WriteLine($"{document.Members.Count} barras, {document.Nodes.Count} nós e {document.Supports.Count} apoios gravados em {output}");
return 0;
