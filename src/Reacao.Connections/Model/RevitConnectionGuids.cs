namespace Reacao.Connections.Model;

public static partial class RevitConnections
{
    /// <summary>
    /// Identificador (ConnectionGuid) de cada tipo que a tabela usa, lido do catálogo do Revit 2026. Não muda com o idioma, e
    /// com ele o add-in cria o tipo que o projeto ainda não carregou.
    /// </summary>
    public static IReadOnlyDictionary<string, Guid> Guids { get; } = new Dictionary<string, Guid>(StringComparer.Ordinal)
    {
        ["Base plate"] = new("9fb5cfc8-14d0-4323-91e7-52e9724902a3"),
        ["Tube base plate"] = new("0ae8bf0c-e00d-48c6-94d3-1075fa614ce7"),
        ["Corner base plate"] = new("b0b65fab-3fca-4013-8648-1d90028368b4"),
        ["Base plate cut"] = new("751f100d-d00d-4b31-afc5-6ffa69d72b96"),
        ["Base plate with traverse, bolted"] = new("fd526e5c-7ea3-45a4-86f6-0aa1a5b16c31"),
        ["Base plate with traverse, welded"] = new("45825e02-747c-4478-9d03-c3f33064b619"),
        ["Knee of frame with plate haunch and end plate"] = new("ec89a948-a1de-432c-8ff7-83ae092ed7fc"),
        ["Knee of frame at web with plate haunch and end plate"] = new("4dc6a2f3-5fb7-45fc-9221-0ac68e339174"),
        ["Column beam seat angle"] = new("0935826a-b8bc-4bd5-a3f0-e28aaf176c47"),
        ["Column beam seat T"] = new("7945accf-377f-48f8-9ddc-1f88862f2aca"),
        ["Seated beam connection"] = new("c1e88268-6554-4cb0-aa57-114bdff47aa4"),
        ["Stiffened seated beam connection"] = new("696060cf-03e9-477e-8f56-b6edfca37ed3"),
        ["Beam seat T"] = new("18d0b83a-c58a-4bb7-9b26-30f2baf29ec6"),
        ["Moment connection"] = new("0e907482-eda6-4d62-818e-32793581be11"),
        ["Moment flange plates"] = new("2b0d6e80-5624-4da1-8fa9-7c92ee0ee56f"),
        ["Moment flange T"] = new("71170fdb-f88b-448d-a473-b0daf6ff7112"),
        ["Apex haunch"] = new("adddcb8d-64d9-4d28-98a0-03922aa5b564"),
        ["Front plate splice"] = new("5584d7a3-47b9-4611-a93e-5e9d6cc4f2c7"),
        ["Splice joint"] = new("2e107b7c-94f0-42ea-80c8-ced26e7263df"),
        ["Cranked beam to beam"] = new("4e6e0749-fb2f-43a2-806a-e5f36410f2b1"),
        ["Clip angle"] = new("a42c5ce5-91c5-47e4-b445-d053e5bd66db"),
        ["Clip angle - skewed"] = new("7a322ff0-8f23-4f58-b835-cc08ac2f7ed9"),
        ["Double side clip angle"] = new("666e38a8-a729-4c6f-8bb4-64577a169353"),
        ["Single side end plate"] = new("fa5bafcb-727c-48d3-9c7b-09835554aa8e"),
        ["Double side end plate with safety bolt"] = new("44bf5eb1-040a-4fa0-af42-75a5d6950d9c"),
        ["Shear plate"] = new("b490a703-5b6d-4b7a-8471-752133527925"),
        ["Through plate"] = new("eb7fe94d-3afc-4b8d-9327-61b121e34a48"),
        ["Moment connection beam to beam"] = new("feeedd80-e050-4672-b42f-e0302f2f1c2f"),
        ["Platform plate"] = new("5b76c78f-2345-4d27-b1c0-5b91fb8108de"),
        ["Shear splice plate"] = new("69b2fccb-342a-4187-9cd1-a79943535193"),
        ["Gusset plate at one diagonal"] = new("2f697476-9381-4471-abab-682cf3dd810e"),
        ["Single tube brace gusset"] = new("8b8ae862-2989-4d2b-be49-a69f8a01811c"),
        ["Double tube brace gusset"] = new("80d3eade-881b-41bc-b430-a5019811fb62"),
        ["Triple tube brace gusset"] = new("58197b4c-d614-4e01-b3ba-255f694d1c39"),
        ["Gusset plate for 2 diagonals"] = new("8b2486ff-0152-462c-93ef-077cfa4d2af6"),
        ["Gusset plate for 3 diagonals"] = new("d611ee2c-25f3-482f-8171-cb152454aed3"),
        ["Bracing I splice plates single"] = new("8a76b121-a7c5-4647-b293-ce6adc3e01e3"),
        ["Four diagonals - middle gusset plate"] = new("b597edee-123a-4844-8296-fab33d0e6302"),
        ["Gusset plate in center"] = new("58d26bde-0616-4b01-abb5-db1568ed64e6"),
        ["Direct bolt"] = new("eceba902-6046-4c3e-87c5-3899cb66e9f7"),
        ["Tube connection with sandwich plates"] = new("f0dfcc6c-a939-40fe-a04d-20df64646a80"),
        ["Tube end to end"] = new("88d95354-ef9a-4feb-a677-5da767631e5d"),
        ["Purlin connection"] = new("fc161613-6b09-4300-a2a3-e62899f255f1"),
        ["Two purlins with bolts"] = new("8951f31c-bec5-4278-913f-b04315adbdc3"),
        ["Two purlins with welds"] = new("f0b49018-c179-46ad-9d5b-371428bd2d69"),
        ["Lap purlin plate"] = new("71ae95f0-fb56-43fb-aabe-b5683b5e8e6f"),
        ["Stair end plate with cope"] = new("c2d2d196-c40e-4d31-ac34-3f7c8cdf70ab"),
        ["Stair angle at the top"] = new("3f47b7c9-60d6-4135-857c-fd0677afaf8f"),
        ["Railing post connection"] = new("34d04592-4119-44a3-8437-8bc6af28cd9d"),
        ["Side rail connection bolts"] = new("726d3f9b-cf93-4be8-bfc7-fa665e6fb260"),
    };
}
