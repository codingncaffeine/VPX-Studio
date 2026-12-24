using System.Text;
using VpxStudio.Core.Catalog;

namespace VpxStudio.Core.Tests;

/// <summary>A small made-up catalog in the published format.</summary>
internal static class Sample
{
    public const string GamesJson = """
        [
          {
            "id": "g-comet", "name": "Comet Chasers", "manufacturer": "Northwind", "year": 1987, "type": "SS", "players": 4,
            "designers": ["Ada Fields"], "theme": ["Space"], "updatedAt": 30, "broken": false,
            "tableFiles": [
              { "id": "t1", "version": "1.0", "tableFormat": "VPX", "authors": ["quillmaker"], "updatedAt": 10,
                "imgUrl": "https://example.org/img/old.webp", "comment": null,
                "urls": [ { "url": "https://example.org/old", "broken": true }, { "url": "https://example.org/files/1" } ] },
              { "id": "t2", "version": "2.0", "tableFormat": "VPX", "authors": ["quillmaker", "brasswork"], "updatedAt": 20,
                "imgUrl": "https://example.org/img/new.webp", "urls": [ { "url": "https://example.org/files/2" } ] },
              { "id": "t3", "version": "0.9", "tableFormat": "FP", "authors": ["someone"], "updatedAt": 25,
                "imgUrl": "https://example.org/img/other.webp", "urls": [] }
            ],
            "romFiles": [ { "id": "r1", "version": "comet_l4", "updatedAt": 5, "urls": [ { "url": "https://example.org/rom/1" } ] } ]
          },
          {
            "id": "g-comet2", "name": "Comet Chasers II: The Return", "manufacturer": "Northwind", "year": 1991, "updatedAt": 5,
            "tableFiles": [ { "id": "t4", "version": "1.1", "tableFormat": "VPX", "authors": ["brasswork"], "updatedAt": 3, "urls": [] } ],
            "romFiles": [ { "id": "r2", "version": "comet2_a1", "updatedAt": 5, "urls": [] } ]
          },
          {
            "id": "g-harbor", "name": "The Adventures of Harbor & Lighthouse", "manufacturer": "Eastwick Games", "year": 1993, "updatedAt": 5,
            "imgUrl": "https://example.org/img/harbor.webp",
            "tableFiles": [ { "id": "t5", "version": "3", "authors": ["tidewater"], "updatedAt": 3, "urls": [] } ],
            "romFiles": [ { "id": "r3", "version": "harbor_320", "updatedAt": 5, "urls": [] } ]
          },
          {
            "id": "g-orchard", "name": "Orchard Fever", "manufacturer": "Original", "year": 2020, "updatedAt": 5,
            "tableFiles": null
          }
        ]
        """;

    public const string MediaJson = """
        {
          "g-comet": {
            "1k": { "bg": "https://example.org/m/comet/1k/bg.png", "bg_md5": "aa", "table": "https://example.org/m/comet/1k/table.png", "table_md5": "bb" },
            "4k": { "table": "https://example.org/m/comet/4k/table.png", "table_md5": "cc" },
            "wheel": "https://example.org/m/comet/wheel.png", "wheel_md5": "dd",
            "version": "0123"
          },
          "g-harbor": { "flyer": "https://example.org/m/harbor/flyer.png" }
        }
        """;

    public static Task<GameCatalog> CatalogAsync() => GameCatalog.LoadAsync(new MemoryStream(Encoding.UTF8.GetBytes(GamesJson)));

    public static Task<MediaIndex> MediaAsync() => MediaIndex.LoadAsync(new MemoryStream(Encoding.UTF8.GetBytes(MediaJson)));
}
