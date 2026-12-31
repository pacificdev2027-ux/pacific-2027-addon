using System;
using System.IO;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;

// Usage:
//   Validate <campaign.json> [...]                       check campaigns with the core's own loader
//   Validate --bake <campaign.json> <lowres.raw> <world>  bake land_cells/land_raster/land_borders (and sectors.bin) like the Campaign Editor
int failed = 0;
if (args.Length >= 4 && args[0] == "--bake")
{
    var full = Path.GetFullPath(args[1]);
    var folder = Path.GetDirectoryName(full);
    var def = CampaignDefinition.Load(full);
    string heightmap = args[2], world = args[3];
    if (def.landNations != null && def.landNations.Count > 0)
    {
        var baker = LandBaker.BakeCampaign(def, LandBaker.LandHeights(def, heightmap), SectorMap.HeightmapHashOf(heightmap), world, folder);
        Console.WriteLine($"BAKED land map: {baker.Map.Cells.Count} cells");
    }
    var sectors = SectorMap.Bake(def, DynamicCampaignMod.Core.Geo.Heightmap.Load(def.bounds, heightmap).Carve(def.straits));
    sectors.HeightmapHash = SectorMap.HeightmapHashOf(heightmap);
    sectors.Write(folder);
    Console.WriteLine("BAKED sectors.bin");
    return 0;
}

foreach (var path in args)
{
    var full = Path.GetFullPath(path);
    try
    {
        var def = CampaignDefinition.Load(full);
        Console.WriteLine($"OK    {def.Id}: {def.bases?.Count} bases, {def.forces?.Count} forces, {def.catalogue?.Count} catalogue entries"
                          + (def.landNations?.Count > 0 ? $", land war: {def.landNations.Count} countries, {def.landWar?.divisions?.Count ?? 0} divisions, {def.landWar?.regions?.Count ?? 0} regions" : ""));
        foreach (var note in def.LoadNotes) Console.WriteLine($"      note: {note}");

        // The game re-bakes nothing at runtime: the baked maps must come from the same inputs.
        var folder = Path.GetDirectoryName(full);
        var sectors = SectorMap.Load(folder);
        var want = SectorMap.InputsHash(def);
        if (sectors.CampaignHash == want) Console.WriteLine("OK    sectors.bin matches the campaign's bounds, straits and sectors");
        else { failed++; Console.WriteLine($"FAIL  sectors.bin is stale: baked for {sectors.CampaignHash}, campaign needs {want}"); }
        if (def.landNations?.Count > 0)
        {
            var landFile = Path.Combine(folder, "land_cells.bin");
            if (!File.Exists(landFile)) { failed++; Console.WriteLine("FAIL  land_cells.bin missing: run convert.ps1 -Bake"); }
            else
            {
                var land = LandMap.Load(folder);
                var landWant = LandMap.CampaignInputsHash(def);
                if (land.CampaignHash == landWant) Console.WriteLine($"OK    land map matches the campaign ({land.Cells.Count} cells)");
                else { failed++; Console.WriteLine("FAIL  land map is stale: run convert.ps1 -Bake"); }
            }
        }
    }
    catch (Exception ex)
    {
        failed++;
        var e = ex is System.Reflection.TargetInvocationException t && t.InnerException != null ? t.InnerException : ex;
        Console.WriteLine($"FAIL  {full}\n      {e.GetType().Name}: {e.Message}");
        if (e is not InvalidDataException) Console.WriteLine(e.StackTrace);
    }
}
return failed;
