// <copyright file="LuisSamples.cs" company="Defra">
// Copyright (c) Defra. All rights reserved.
// </copyright>

namespace Defra.Livestock.Api.Tests.Luis;

using Defra.Livestock.Integrations.Luis;

/// <summary>
/// Export pages shaped like the LUIS sample (external_systems/luis/sample_response.json), with made-up keeper details:
/// the real sample holds keepers' names and addresses, so it is not copied into the repo.
/// </summary>
internal static class LuisSamples
{
    /// <summary>A page with both ears of one tag number, as LUIS sends a new tag.</summary>
    public const string PageJson = """
        {
          "Tags": [
            {
              "Entity_Type": "O", "Entity_Id": 5445054, "Export_Id": 111484, "Status": "New", "Country": "UK",
              "CPH": "01/001/0003", "Herd": "240001", "For_Tag": 1, "Tag_Replica_Count": 0, "Replacement": false,
              "Order_Type_Id": "Conventional", "Order_Date": "2026-08-28T15:03:02.6593015", "Species": "C",
              "Defra_Ref": "5445054", "Colour": "Yellow", "Species_Iso": 2, "Replica_Count_Display": 0,
              "Tag": { "Animal_No": 4599, "HasEID": false, "HasInternal": false, "Upgraded_To_EID": false,
                       "Printed_Tag": "UK240001304599", "Link_Tag": null, "Upgrade_Tag": null },
              "Manufacturer": { "Manufacturer_Id": 33, "Manufacturer_Name": "Allflex UK Group Ltd", "ETAS_Id": "50", "CETAS_Id": "050" },
              "Approved_Tag": { "Approved_Tag_Id": 1085, "Tag_Name": "Ultra Junior Visual", "Tag_EID": false, "Tag_Primary": true,
                                "Tag_Slaughter": false, "Legacy_Code": "050_0", "Manufacturers_Code": null, "Tag_Class_Name": "Flag" },
              "KeeperDetails": { "OCCUPIER_TITLE": "Mx", "OCCUPIER_NAME": "A Keeper", "POSTCODE": "ZZ99 9ZZ", "TELEPHONE": "00000000000" }
            },
            {
              "Entity_Type": "O", "Entity_Id": 5445054, "Export_Id": 111484, "Status": "New", "Country": "UK",
              "CPH": "01/001/0003", "Herd": "240001", "For_Tag": 2, "Tag_Replica_Count": 0, "Replacement": false,
              "Order_Type_Id": "Conventional", "Order_Date": "2026-01-28T15:03:02", "Species": "C",
              "Defra_Ref": "5445055", "Colour": "Yellow", "Species_Iso": 2, "Replica_Count_Display": 0,
              "Tag": { "Animal_No": 4599, "HasEID": false, "HasInternal": false, "Upgraded_To_EID": false,
                       "Printed_Tag": "UK240001304599", "Link_Tag": null, "Upgrade_Tag": null },
              "Manufacturer": { "Manufacturer_Id": 33, "Manufacturer_Name": "Allflex UK Group Ltd", "ETAS_Id": "50", "CETAS_Id": "050" },
              "Approved_Tag": { "Approved_Tag_Id": 1086, "Tag_Name": "Ultra Button TST", "Tag_EID": false, "Tag_Primary": false,
                                "Tag_Slaughter": false, "Legacy_Code": "050_1", "Manufacturers_Code": null, "Tag_Class_Name": "Button" },
              "KeeperDetails": { "OCCUPIER_TITLE": "Mx", "OCCUPIER_NAME": "A Keeper", "POSTCODE": "ZZ99 9ZZ", "TELEPHONE": "00000000000" }
            }
          ],
          "Records": 2,
          "Further": false
        }
        """;

    private static int nextTag = Random.Shared.Next(100_000, 900_000);

    /// <summary>A tag number no other test uses.</summary>
    /// <returns>The tag number.</returns>
    public static string NewTag() => $"UK240001{Interlocked.Increment(ref nextTag):D6}";

    /// <summary>A record for one ear, as the mapper makes it.</summary>
    /// <param name="tag">The tag number.</param>
    /// <param name="forTag">The ear.</param>
    /// <param name="status">The LUIS status.</param>
    /// <param name="replicaCount">The replica count.</param>
    /// <param name="cph">The CPH.</param>
    /// <returns>The record.</returns>
    public static LuisTagRecord Record(string tag, int forTag, string status = "New", int replicaCount = 0, string? cph = "01/001/0003") => new()
    {
        Tag = tag,
        ForTag = forTag,
        Status = status,
        Cph = cph,
        Herd = "240001",
        Country = "UK",
        Colour = "Yellow",
        OrderType = "Conventional",
        OrderDate = new DateTimeOffset(2026, 8, 28, 15, 3, 2, TimeSpan.FromHours(1)),
        DefraRef = "5445054",
        ReplicaCount = replicaCount,
        Manufacturer = new LuisTagManufacturer("33", "Allflex UK Group Ltd"),
        Specification = forTag == 1
            ? new LuisTagSpecification("1085", "Ultra Junior Visual", false, true, false, "050_0", null, "Flag")
            : new LuisTagSpecification("1086", "Ultra Button TST", false, false, false, "050_1", null, "Button"),
    };

    /// <summary>A message holding the given records.</summary>
    /// <param name="records">The records.</param>
    /// <returns>The message.</returns>
    public static ImportLuisTags Message(params LuisTagRecord[] records) => new()
    {
        ExportIds = [111484],
        Part = 1,
        Parts = 1,
        Tags = records,
    };
}
