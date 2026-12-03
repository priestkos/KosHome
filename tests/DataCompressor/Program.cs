using KosHome.Apps.DataCompressor;
using KosHome.Apps.DataCompressor.Logic;

// Usage: dotnet run [-- --real <folder of .tex copies>]   (the real-file pass is skipped when no folder is given)
var checks = 0;
var failures = 0;

void Check(string name, bool condition, string detail = "")
{
    checks++;
    if (condition) return;
    failures++;
    Console.WriteLine($"FAIL {name}: {detail}");
}

var scratch = Path.Combine(Path.GetTempPath(), "kh-dcomp-tests-" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(scratch);

// Builds a .tex: header from the real BuildHeader, every level filled with its own byte (level i = 0x10 + i).
byte[] MakeTex(uint format, int w, int h, int mips, bool flag = false, byte arraySize = 0, uint attribute = TexFile.Texture2D)
{
    var header = TexFile.BuildHeader(attribute, format, w, h, mips, flag, arraySize, [0, 1, 2]);
    using var ms = new MemoryStream();
    ms.Write(header);
    for (var i = 0; i < mips; i++)
    {
        var size = TexFile.MipBytes(format, Math.Max(1, w >> i), Math.Max(1, h >> i));
        ms.Write(Enumerable.Repeat((byte)(0x10 + i), (int)size).ToArray());
    }

    return ms.ToArray();
}

TexInfo Info(byte[] file) => TexFile.Parse(file.AsSpan(0, Math.Min(80, file.Length)), file.Length, out _)!;

try
{
    // ---- Mip and chain sizes ------------------------------------------------------------------------------------
    Check("mip-bc7-2048", TexFile.MipBytes(TexFile.Bc7, 2048, 2048) == 4_194_304);
    Check("mip-bc1-4", TexFile.MipBytes(TexFile.Bc1, 4, 4) == 8);
    Check("mip-bc7-1x1-one-block", TexFile.MipBytes(TexFile.Bc7, 1, 1) == 16);
    Check("mip-bc7-6x6-four-blocks", TexFile.MipBytes(TexFile.Bc7, 6, 6) == 64);
    Check("mip-bgra-3x5", TexFile.MipBytes(TexFile.B8G8R8A8, 3, 5) == 60);
    Check("mip-bgra4", TexFile.MipBytes(TexFile.B4G4R4A4, 8, 8) == 128);
    // 5,592,432: the BC7 2048x2048 12-level chain texconv wrote in the AetherPress probe (file 5,592,512 = +80 header).
    Check("chain-bc7-2048", TexFile.ChainBytes(TexFile.Bc7, 2048, 2048, 0, 12) == 5_592_432, TexFile.ChainBytes(TexFile.Bc7, 2048, 2048, 0, 12).ToString());
    Check("chain-bgra-1024-11", TexFile.ChainBytes(TexFile.B8G8R8A8, 1024, 1024, 0, 11) + 80 == 5_592_484); // probe's glove_d.tex size
    Check("levels-2048x1024", TexFile.FullChainLevels(2048, 1024) == 12);
    Check("levels-8192-capped", TexFile.FullChainLevels(8192, 8192) == 13);
    Check("levels-1", TexFile.FullChainLevels(1, 1) == 1);
    Check("levels-1000", TexFile.FullChainLevels(1000, 600) == 10);

    // ---- Header parse / build round trip -------------------------------------------------------------------------
    foreach (var (fmt, w, h, m) in new[] { (TexFile.B8G8R8A8, 64, 32, 7), (TexFile.Bc7, 128, 128, 8), (TexFile.Bc5, 256, 64, 9), (TexFile.Bc1, 16, 16, 5), (TexFile.Bc3, 1024, 512, 1) })
    {
        var f = MakeTex(fmt, w, h, m);
        var i = TexFile.Parse(f.AsSpan(0, 80), f.Length, out var err);
        Check($"parse-{TexFile.FormatName(fmt)}", i is not null && i.Format == fmt && i.Width == w && i.Height == h && i.MipCount == m && i.IsRegular && i.DataEnd == f.Length, err ?? "");
        var rebuilt = TexFile.BuildHeader(i!.Attribute, i.Format, i.Width, i.Height, i.MipCount, i.MipFlag, i.ArraySize, i.LodOffsets);
        Check($"roundtrip-{TexFile.FormatName(fmt)}", rebuilt.AsSpan().SequenceEqual(f.AsSpan(0, 80)));
    }

    // Byte 14 bit 7 is a flag, not part of the count (AetherPress read 14..15 as one ushort and rejected these files).
    var flagged = MakeTex(TexFile.B8G8R8A8, 32, 32, 6, flag: true, arraySize: 1);
    Check("flag-byte14", flagged[14] == 0x86 && flagged[15] == 1, $"{flagged[14]:X2} {flagged[15]}");
    var fi = Info(flagged);
    Check("flag-mips-6", fi.MipCount == 6 && fi.MipFlag && fi.ArraySize == 1 && fi.IsRegular, $"{fi.MipCount} {fi.MipFlag}");
    Check("flag-roundtrip", TexFile.BuildHeader(fi.Attribute, fi.Format, 32, 32, 6, fi.MipFlag, fi.ArraySize, fi.LodOffsets).AsSpan().SequenceEqual(flagged.AsSpan(0, 80)));

    string? E(byte[] f) { TexFile.Parse(f.AsSpan(0, Math.Min(80, f.Length)), f.Length, out var e); return e; }
    Check("reject-cube", E(MakeTex(TexFile.B8G8R8A8, 8, 8, 1, attribute: 0x0200_0000 | TexFile.Texture2D)) is not null);
    var zeroMips = MakeTex(TexFile.B8G8R8A8, 8, 8, 1); zeroMips[14] = 0;
    Check("reject-0-mips", E(zeroMips)?.Contains("mip") == true, E(zeroMips) ?? "");
    var manyMips = MakeTex(TexFile.B8G8R8A8, 8, 8, 1); manyMips[14] = 14;
    Check("reject-14-mips", E(manyMips) is not null);
    var unknown = MakeTex(TexFile.B8G8R8A8, 8, 8, 1); BitConverter.GetBytes(0x9999u).CopyTo(unknown, 4);
    Check("reject-unknown-format", E(unknown)?.Contains("unknown") == true);
    Check("reject-short", E(new byte[40]) is not null);
    var truncated = MakeTex(TexFile.B8G8R8A8, 16, 16, 5)[..(80 + 1024 + 256 + 10)];
    var ti = Info(truncated);
    Check("truncated-usable-2", ti.UsableMips == 2 && !ti.IsRegular, ti.UsableMips.ToString());
    var stale = MakeTex(TexFile.Bc7, 64, 64, 4); BitConverter.GetBytes(0x800050u).CopyTo(stale, 28 + 4); // Bibo+-style stale offset
    var si = Info(stale);
    Check("stale-offset-irregular", si.UsableMips == 1 && !si.IsRegular, si.UsableMips.ToString());
    Check("lod-clamped", TexFile.BuildHeader(TexFile.Texture2D, TexFile.Bc7, 4, 4, 2, false, 0, [0, 1, 2])[24] == 1);

    // ---- Dropping top mip levels: bytes copied, header rebuilt --------------------------------------------------
    var src = MakeTex(TexFile.B8G8R8A8, 16, 8, 5, flag: true, arraySize: 1);
    var srcPath = Path.Combine(scratch, "drop-src.tex");
    File.WriteAllBytes(srcPath, src);
    using (var outMs = new MemoryStream())
    {
        TexFile.WriteWithoutTopMips(srcPath, Info(src), 2, outMs);
        var d = outMs.ToArray();
        var di = Info(d);
        Check("drop-dims", di.Width == 4 && di.Height == 2 && di.MipCount == 3 && di.IsRegular && di.Format == TexFile.B8G8R8A8, $"{di.Width}x{di.Height}x{di.MipCount}");
        Check("drop-keeps-flags", di.MipFlag && di.ArraySize == 1 && di.Attribute == TexFile.Texture2D);
        var expected = src.AsSpan((int)Info(src).SurfaceOffsets[2]).ToArray();
        Check("drop-bytes-identical", d.AsSpan(80).SequenceEqual(expected), $"{d.Length - 80} vs {expected.Length}");
        Check("drop-first-level-is-old-2", d[80] == 0x12 && d[^1] == 0x14);
        Check("drop-lod-clamped", BitConverter.ToUInt32(d, 16 + 8) == 2u);
    }

    bool Throws(Action a) { try { a(); return false; } catch (Exception) { return true; } }
    var truncPath = Path.Combine(scratch, "trunc.tex");
    File.WriteAllBytes(truncPath, truncated);
    Check("drop-refuses-irregular", Throws(() => TexFile.WriteWithoutTopMips(truncPath, Info(truncated), 1, new MemoryStream())));
    Check("drop-refuses-all-levels", Throws(() => TexFile.WriteWithoutTopMips(srcPath, Info(src), 5, new MemoryStream())));
    Check("drop-refuses-0", Throws(() => TexFile.WriteWithoutTopMips(srcPath, Info(src), 0, new MemoryStream())));
    using (var bc = new MemoryStream())
    {
        var bcSrc = MakeTex(TexFile.Bc7, 4096, 4096, 13);
        var bcPath = Path.Combine(scratch, "bc.tex");
        File.WriteAllBytes(bcPath, bcSrc);
        TexFile.WriteWithoutTopMips(bcPath, Info(bcSrc), 1, bc);
        Check("drop-bc7-4096-to-2048-size", bc.Length == 5_592_512, bc.Length.ToString());
    }

    // ---- Roles from game paths ------------------------------------------------------------------------------------
    var roleCases = new (string Path, TexRole Role, bool Body)[]
    {
        ("chara/equipment/e0001/texture/v01_c0101e0001_top_d.tex", TexRole.Diffuse, false),
        ("chara/equipment/e0001/texture/v01_c0101e0001_top_n.tex", TexRole.Normal, false),
        ("chara/equipment/e0001/texture/v01_c0101e0001_top_m.tex", TexRole.Mask, false),
        ("chara/equipment/e0001/texture/v01_c0101e0001_top_s.tex", TexRole.Mask, false), // AetherPress called _s a Base
        ("chara/equipment/e6200/texture/v01_c0201e6200_top_mask.tex", TexRole.Mask, false),
        ("chara/equipment/e6200/texture/v01_c0201e6200_top_norm.tex", TexRole.Normal, false),
        ("chara/equipment/e6200/texture/v01_c0201e6200_top_base.tex", TexRole.Diffuse, false),
        ("chara/equipment/e6200/texture/v01_c0201e6200_top_id.tex", TexRole.Id, false),
        ("chara/weapon/w0101/obj/body/b0001/texture/v01_w0101b0001_n.tex", TexRole.Normal, false),
        ("Chara\\Accessory\\a0001\\texture\\v01_c0101a0001_ear_D.tex", TexRole.Diffuse, false),
        ("chara/human/c0101/obj/body/b0001/texture/c0101b0001_base.tex", TexRole.Diffuse, true),
        ("chara/human/c1801/obj/hair/h0001/texture/c1801h0001_hir_norm.tex", TexRole.Normal, true),
        ("chara/bibo_mid_base.tex", TexRole.Diffuse, true),
        ("chara/nyaughty/eve/body_d.tex", TexRole.Diffuse, true), // AetherPress's skin protection missed custom body paths
        ("chara/common/texture/skin_m.tex", TexRole.Mask, true),
        ("ui/uld/JobHudSAM0.tex", TexRole.NotCharacter, false),
        ("vfx/common/texture/x_d.tex", TexRole.NotCharacter, false),
        ("chara/equipment/e0001/material/v0001/mt_c0101e0001_top_a.mtrl", TexRole.NotCharacter, false),
        ("chara/equipment/e0001/texture/decal.tex", TexRole.Other, false),
    };
    foreach (var (p, role, body) in roleCases)
        Check($"role {p}", TexRoles.FromGamePath(p) == role && TexRoles.IsBodyPath(p) == body, $"{TexRoles.FromGamePath(p)} body={TexRoles.IsBodyPath(p)}");
    Check("combine-same", TexRoles.Combine(["chara/equipment/a/x_n.tex", "chara/equipment/b/y_norm.tex"]) == TexRole.Normal);
    Check("combine-mixed", TexRoles.Combine(["chara/equipment/a/x_n.tex", "chara/equipment/b/y_d.tex"]) == TexRole.Mixed);
    Check("combine-none", TexRoles.Combine([]) == TexRole.Unused);

    // ---- Redirects and scanning ---------------------------------------------------------------------------------
    var mods = Path.Combine(scratch, "mods");
    var modDir = "Test Mod [v1]"; // brackets: glob patterns break on these, plain enumeration must not
    var modFolder = Path.Combine(mods, modDir);
    Directory.CreateDirectory(Path.Combine(modFolder, "tex"));
    File.WriteAllText(Path.Combine(modFolder, "meta.json"), "{\"Name\":\"Test Mod\",\"Description\":\"x\\n\\nCompressed by AetherPress — Saved 1.00 MB\"}");
    File.WriteAllText(Path.Combine(modFolder, "default_mod.json"), """
        { "Name": "", "Files": {
            "chara/equipment/e0001/texture/v01_c0101e0001_top_d.tex": "tex\\top_d.tex",
            "chara/equipment/e0001/texture/v01_c0101e0001_top_n.tex": "tex/top_n.tex",
            "chara/human/c0101/obj/body/b0001/texture/c0101b0001_base.tex": "tex\\skin_d.tex",
            "chara/equipment/e0001/texture/escape_d.tex": "..\\..\\evil.tex",
            "chara/equipment/e0001/texture/rooted_d.tex": "C:\\Windows\\x.tex",
            "chara/equipment/e0001/texture/gone_d.tex": "tex\\gone.tex"
          }, "FileSwaps": { "chara/a_d.tex": "chara/b_d.tex" }, "Manipulations": [] }
        """);
    File.WriteAllText(Path.Combine(modFolder, "group_001_colour.json"), """
        { "Name": "Colour", "Type": "Single", "Options": [
            { "Name": "Red", "Files": { "chara/equipment/e0001/texture/v01_c0101e0001_top_d.tex": "tex\\red_d.tex" } },
            { "Name": "Mask", "Files": { "chara/equipment/e0001/texture/v01_c0101e0001_top_m.tex": "tex/top_m.tex",
                                          "chara/equipment/e0001/texture/v01_c0101e0001_top_id.tex": "tex/top_id.tex" } } ] }
        """);
    File.WriteAllText(Path.Combine(modFolder, "group_002_broken.json"), "{ not json");
    File.WriteAllBytes(Path.Combine(modFolder, "tex", "top_d.tex"), MakeTex(TexFile.B8G8R8A8, 64, 64, 1));
    File.WriteAllBytes(Path.Combine(modFolder, "tex", "red_d.tex"), MakeTex(TexFile.B8G8R8A8, 128, 128, 8));
    File.WriteAllBytes(Path.Combine(modFolder, "tex", "top_n.tex"), MakeTex(TexFile.Bc7, 128, 128, 8));
    File.WriteAllBytes(Path.Combine(modFolder, "tex", "skin_d.tex"), MakeTex(TexFile.B8G8R8A8, 64, 64, 1));
    File.WriteAllBytes(Path.Combine(modFolder, "tex", "top_m.tex"), MakeTex(TexFile.B8G8R8A8, 32, 32, 6));
    File.WriteAllBytes(Path.Combine(modFolder, "tex", "top_id.tex"), MakeTex(TexFile.B8G8R8A8, 32, 32, 1));
    File.WriteAllBytes(Path.Combine(modFolder, "tex", "unused_d.tex"), MakeTex(TexFile.B8G8R8A8, 32, 32, 1));

    var problems = new List<string>();
    var redirects = ModScanner.ReadRedirects(modFolder, problems);
    Check("redirect-count", redirects.Count == 7, string.Join(",", redirects.Keys));
    Check("redirect-forward-slash", redirects.ContainsKey("tex/top_d.tex") && redirects.ContainsKey("tex/top_n.tex"));
    Check("redirect-escape-refused", !redirects.Keys.Any(k => k.Contains("evil")) && problems.Any(p => p.Contains("evil")), string.Join(" | ", problems));
    Check("redirect-rooted-refused", !redirects.Keys.Any(k => k.Contains("Windows", StringComparison.OrdinalIgnoreCase)));
    Check("redirect-bad-json-reported", problems.Any(p => p.StartsWith("group_002_broken.json")), string.Join(" | ", problems));
    Check("redirect-fileswaps-ignored", !redirects.Values.Any(v => v.Contains("chara/b_d.tex")));
    Check("contained-plain", ModScanner.ContainedRel(@"C:\m\", "a\\b.tex") == "a/b.tex");
    Check("contained-dotdot", ModScanner.ContainedRel(@"C:\m\", "a\\..\\..\\b.tex") is null);
    Check("contained-empty", ModScanner.ContainedRel(@"C:\m\", " ") is null);
    Check("folder-name-rules", ModScanner.IsPlainFolderName("Test Mod [v1]") && !ModScanner.IsPlainFolderName("..") && !ModScanner.IsPlainFolderName("a\\b") && !ModScanner.IsPlainFolderName(""));

    var scan = ModScanner.Scan(mods, modDir, "Test Mod", CancellationToken.None);
    Check("scan-tagged", scan.AetherPressTagged);
    Check("scan-6-textures", scan.Textures.Count == 6, string.Join(",", scan.Textures.Select(t => t.Rel)));
    Check("scan-missing-reported", scan.Problems.Any(p => p.Contains("gone.tex")), string.Join(" | ", scan.Problems));
    Check("scan-unused-not-listed", scan.Textures.All(t => !t.Rel.Contains("unused")));
    Check("scan-skin-body", scan.Textures.Single(t => t.Rel == "tex/skin_d.tex").Body);
    Check("scan-bad-folder", ModScanner.Scan(mods, "..", "x", CancellationToken.None).Problems.Count == 1);

    // ---- Planner -----------------------------------------------------------------------------------------------------
    TexEntry Entry(string gamePath, byte[] file, string rel = "t.tex")
    {
        var info = TexFile.Parse(file.AsSpan(0, Math.Min(80, file.Length)), file.Length, out var err);
        return new TexEntry(rel, [gamePath], TexRoles.FromGamePath(gamePath), TexRoles.IsBodyPath(gamePath), info, err, file.Length, DateTime.UnixEpoch);
    }

    var bc7 = new RolePolicy { Format = TargetFormat.Bc7 };
    var keep = new RolePolicy { Format = TargetFormat.Keep };
    const string D = "chara/equipment/e0001/texture/v01_c0101e0001_top_d.tex";
    const string N = "chara/equipment/e0001/texture/v01_c0101e0001_top_n.tex";

    var p1 = Planner.Plan(Entry(D, MakeTex(TexFile.B8G8R8A8, 2048, 2048, 1)), bc7, true, false);
    Check("plan-bgra-to-bc7", p1.Change && p1.Steps == PlanSteps.ConvertOnly && p1.NewFormat == TexFile.Bc7 && p1.NewSize == 5_592_512, $"{p1.Reason} {p1.NewSize}");
    Check("plan-saving", p1.Saving == 80 + 2048L * 2048 * 4 - 5_592_512 && p1.VramSaving == 2048L * 2048 * 4 - 5_592_432, $"{p1.Saving} {p1.VramSaving}");

    // AetherPress turned a BC7 normal into 4x larger BGRA; here an already compressed texture is never re-encoded.
    var p2 = Planner.Plan(Entry(N, MakeTex(TexFile.Bc7, 2048, 2048, 12)), keep, true, false);
    Check("plan-bc7-normal-kept", !p2.Change && p2.Reason == "already compressed", p2.Reason);
    var p2b = Planner.Plan(Entry(N, MakeTex(TexFile.Bc7, 2048, 2048, 12)), bc7, true, false);
    Check("plan-bc7-never-reencoded", !p2b.Change && p2b.Reason == "already compressed", p2b.Reason);
    var p2c = Planner.Plan(Entry(N, MakeTex(TexFile.Bc5, 1024, 1024, 11)), bc7, true, false);
    Check("plan-bc5-never-reencoded", !p2c.Change, p2c.Reason);

    var p3 = Planner.Plan(Entry(N, MakeTex(TexFile.Bc7, 4096, 4096, 13)), new RolePolicy { Format = TargetFormat.Keep, MaxSide = 2048 }, true, false);
    Check("plan-bc7-4k-drop", p3.Change && p3.Steps == PlanSteps.DropOnly && p3.Drop == 1 && p3.NewWidth == 2048 && p3.NewSize == 5_592_512, $"{p3.Steps} {p3.NewSize}");

    var p4 = Planner.Plan(Entry(D, MakeTex(TexFile.B8G8R8A8, 4096, 4096, 1)), new RolePolicy { Format = TargetFormat.Bc7, MaxSide = 2048 }, true, false);
    Check("plan-convert-then-drop", p4.Change && p4.Steps == PlanSteps.ConvertThenDrop && p4.Drop == 1 && p4.NewSize == 5_592_512, $"{p4.Steps} {p4.NewSize}");
    var p5 = Planner.Plan(Entry(D, MakeTex(TexFile.B8G8R8A8, 4096, 4096, 13)), new RolePolicy { Format = TargetFormat.Bc7, MaxSide = 1024 }, true, false);
    Check("plan-drop-then-convert", p5.Change && p5.Steps == PlanSteps.DropThenConvert && p5.Drop == 2 && p5.NewWidth == 1024 &&
                                    p5.NewSize == 80 + TexFile.ChainBytes(TexFile.Bc7, 1024, 1024, 0, 11), $"{p5.Steps} {p5.NewSize}");
    var p6 = Planner.Plan(Entry(D, MakeTex(TexFile.Bc7, 4096, 4096, 1)), new RolePolicy { Format = TargetFormat.Bc7, MaxSide = 2048 }, true, false);
    Check("plan-no-stored-levels", !p6.Change && p6.Reason.Contains("no smaller copy"), p6.Reason);
    var p7 = Planner.Plan(Entry(D, MakeTex(TexFile.B8G8R8A8, 394, 338, 1)), bc7, true, false);
    Check("plan-not-multiple-of-4", !p7.Change && p7.Reason.Contains("multiple of 4"), p7.Reason);
    var p8 = Planner.Plan(Entry(D, MakeTex(TexFile.B8G8R8A8, 1000, 600, 10)), new RolePolicy { Format = TargetFormat.Keep, MaxSide = 256 }, true, false);
    Check("plan-bgra-uneven-ok", p8.Change && p8.Drop == 2 && p8.NewWidth == 250 && p8.NewHeight == 150, $"{p8.Reason}");
    var p9 = Planner.Plan(Entry(D, MakeTex(TexFile.B8G8R8A8, 1000, 600, 10)), new RolePolicy { Format = TargetFormat.Bc7, MaxSide = 256 }, true, false);
    Check("plan-bc-needs-multiple-of-4-after-drop", p9.Change && p9.Drop == 0 && p9.Steps == PlanSteps.ConvertOnly && p9.Reason.Contains("halved"), p9.Reason);
    var p10 = Planner.Plan(Entry(D, MakeTex(TexFile.B8G8R8A8, 1536, 1024, 1)), new RolePolicy { Format = TargetFormat.Keep, MaxSide = 512 }, true, false);
    Check("plan-bgra-no-levels-keep", !p10.Change && p10.Reason.Contains("no smaller copy"), p10.Reason);
    var p11 = Planner.Plan(Entry(D, MakeTex(TexFile.B8G8R8A8, 64, 64, 1)), keep, true, false);
    Check("plan-keep-rule", !p11.Change && p11.Reason.Contains("within your rule"), p11.Reason);
    var p12 = Planner.Plan(Entry(D, MakeTex(TexFile.B4G4R4A4, 64, 64, 1)), bc7, true, false);
    Check("plan-bgra4-not-converted", !p12.Change && p12.Reason.Contains("not converted"), p12.Reason);

    var skin = Entry("chara/human/c0101/obj/body/b0001/texture/c0101b0001_base.tex", MakeTex(TexFile.B8G8R8A8, 64, 64, 1));
    Check("plan-body-protected", !Planner.Plan(skin, bc7, true, false).Change);
    Check("plan-body-unprotected", Planner.Plan(skin, bc7, false, false).Change);
    Check("plan-excluded", Planner.Plan(Entry(D, MakeTex(TexFile.B8G8R8A8, 64, 64, 1)), bc7, true, true).Reason == "excluded by you");
    Check("plan-id", Planner.Plan(Entry("chara/equipment/e1/texture/x_id.tex", MakeTex(TexFile.B8G8R8A8, 64, 64, 1)), bc7, false, false).Reason.StartsWith("ID map"));
    Check("plan-ui", !Planner.Plan(Entry("ui/icon/000000/000001.tex", MakeTex(TexFile.B8G8R8A8, 64, 64, 1)), bc7, false, false).Change);
    Check("plan-other", !Planner.Plan(Entry("chara/equipment/e1/texture/decal.tex", MakeTex(TexFile.B8G8R8A8, 64, 64, 1)), bc7, false, false).Change);
    Check("plan-irregular", Planner.Plan(Entry(D, truncated), bc7, true, false).Reason.StartsWith("irregular"));
    Check("plan-unreadable", Planner.Plan(Entry(D, unknown), bc7, true, false).Reason.StartsWith("unreadable"));
    Check("plan-flagged-ok", Planner.Plan(Entry(D, MakeTex(TexFile.B8G8R8A8, 64, 64, 7, flag: true)), bc7, true, false).Change);

    var config = new Configuration();
    config.Normalize();
    var modPlan = Planner.PlanMod(scan, config);
    Check("planmod-changes", modPlan.ChangeCount == 2 && modPlan.Changes.All(c => c.Entry.Role == TexRole.Diffuse), string.Join(",", modPlan.Changes.Select(c => c.Entry.Rel)));
    Check("planmod-saving-sum", modPlan.Saving == modPlan.Changes.Sum(c => c.Entry.Size - c.NewSize) && modPlan.Saving > 0);
    config.SetExcluded(modDir, "TEX/TOP_D.TEX", true);
    Check("planmod-exclude-file", Planner.PlanMod(scan, config).ChangeCount == 1);
    config.SetExcluded(modDir, "tex/top_d.tex", false);
    Check("planmod-unexclude", Planner.PlanMod(scan, config).ChangeCount == 2 && !config.Excluded!.ContainsKey(modDir));
    config.SetModExcluded(modDir, true);
    Check("planmod-exclude-mod", Planner.PlanMod(scan, config).ChangeCount == 0);
    config.SetModExcluded(modDir, false);

    // ---- Settings defaults and import -------------------------------------------------------------------------------
    var fresh = new Configuration();
    Check("normalize-fills", fresh.Normalize() && fresh.Diffuse!.Format == TargetFormat.Bc7 && fresh.Normal!.Format == TargetFormat.Keep &&
                             fresh.Mask!.Format == TargetFormat.Keep && fresh.OnInstall == InstallMode.Off && fresh.ProtectBody);
    Check("normalize-stable", !fresh.Normalize());
    var weird = new Configuration { Diffuse = new RolePolicy { MaxSide = 3000, Format = (TargetFormat)9 }, BackupCapGb = 0, OnInstall = (InstallMode)7 };
    weird.Normalize();
    Check("normalize-clamps", weird.Diffuse!.MaxSide == 0 && weird.Diffuse.Format == TargetFormat.Keep && weird.BackupCapGb == 1 && weird.OnInstall == InstallMode.Off);

    const string apJson = """
        { "$type": "PenumbraTextureWatcher.Configuration, AetherPress", "Version": 3, "PenumbraPath": "C:\\XIVMods",
          "AutomaticallyCompressNewMods": true, "AutomaticallyCompressEquippedItems": false, "SkipSkinTextures": true,
          "BaseScale": "2K", "BaseFormat": "BC7", "BaseFilter": "Bicubic", "NormalScale": "4K", "NormalFormat": "8.8.8.8 BGRA",
          "NormalFilter": "Bicubic", "MaskScale": "2K", "MaskFormat": "BC7", "MaskFilter": "Bicubic" }
        """;
    var imported = new Configuration();
    var note = LegacyImport.Apply(apJson, imported);
    imported.Normalize();
    Check("import-diffuse", imported.Diffuse is { Format: TargetFormat.Bc7, MaxSide: 2048 });
    Check("import-normal", imported.Normal is { Format: TargetFormat.Keep, MaxSide: 4096 });
    // Masks stay uncompressed (the user's rule): AetherPress's mask rule (BC7 2K here) is ignored and the note says so.
    Check("import-mask-ignored", imported.Mask is { Format: TargetFormat.Keep, MaxSide: 0 } && note!.Contains("mask rule is ignored"), note ?? "");
    Check("import-auto-becomes-ask", imported.OnInstall == InstallMode.Ask && note!.Contains("asks first"), note ?? "");
    Check("import-protect", imported.ProtectBody);
    var bc5 = new Configuration();
    var bc5Note = LegacyImport.Apply(apJson.Replace("\"8.8.8.8 BGRA\"", "\"BC5\"").Replace("\"AutomaticallyCompressNewMods\": true", "\"AutomaticallyCompressNewMods\": false"), bc5);
    Check("import-bc5-to-bc7", bc5.Normal!.Format == TargetFormat.Bc7 && bc5Note!.Contains("BC5") && bc5.OnInstall == InstallMode.Off, bc5Note ?? "");
    Check("import-not-aetherpress", LegacyImport.Apply("{\"Version\":1}", new Configuration()) is null && LegacyImport.Apply("not json", new Configuration()) is null);

    // The user's own AetherPress settings, read in place (never copied, never written). No-op elsewhere.
    var appData = Environment.GetEnvironmentVariable("APPDATA");
    var apPath = appData is null ? null : Path.Combine(appData, "XIVLauncher", "pluginConfigs", "AetherPress.json");
    if (apPath is not null && File.Exists(apPath))
    {
        var before = File.GetLastWriteTimeUtc(apPath);
        var mine = new Configuration();
        Check("import-local-file", LegacyImport.Apply(File.ReadAllText(apPath), mine) is not null);
        Check("import-local-untouched", File.GetLastWriteTimeUtc(apPath) == before);
        mine.Normalize();
        Check("import-local-mask-keep", mine.Mask is { Format: TargetFormat.Keep, MaxSide: 0 }, $"{mine.Mask?.Format}/{mine.Mask?.MaxSide}");
        Console.WriteLine($"  local AetherPress.json -> diffuse {mine.Diffuse?.Format}/{mine.Diffuse?.MaxSide}, normal {mine.Normal?.Format}/{mine.Normal?.MaxSide}, " +
                          $"mask {mine.Mask?.Format}/{mine.Mask?.MaxSide}, on install {mine.OnInstall}, protect {mine.ProtectBody}");
    }

    // ---- Masks are never compressed (the user's standing rule) ------------------------------------------------------
    var handMask = new Configuration { Mask = new RolePolicy { Format = TargetFormat.Bc7, MaxSide = 2048 } };
    Check("mask-config-loads-as-keep", handMask.Normalize() && handMask.Mask is { Format: TargetFormat.Keep, MaxSide: 0 }, $"{handMask.Mask?.Format}/{handMask.Mask?.MaxSide}");
    var keptMask = new Configuration();
    keptMask.Normalize();
    Check("mask-normalize-stable", !keptMask.Normalize());
    const string M = "chara/equipment/e0001/texture/v01_c0101e0001_top_m.tex";
    var maskPlan = Planner.Plan(Entry(M, MakeTex(TexFile.B8G8R8A8, 4096, 4096, 13)), new RolePolicy { Format = TargetFormat.Bc7, MaxSide = 2048 }, false, false);
    Check("mask-planner-skips-hand-policy", !maskPlan.Change && maskPlan.Reason.Contains("mask"), maskPlan.Reason);
    var legacyS = Planner.Plan(Entry("chara/equipment/e0001/texture/v01_c0101e0001_top_s.tex", MakeTex(TexFile.B8G8R8A8, 256, 256, 9)), bc7, false, false);
    Check("mask-planner-skips-legacy-s", !legacyS.Change, legacyS.Reason);
    // A configuration object with a mask rule set by hand and never normalized: still nothing planned for masks.
    var rawMask = new Configuration { Diffuse = Configuration.DefaultDiffuse(), Normal = Configuration.DefaultNormal(),
                                      Mask = new RolePolicy { Format = TargetFormat.Bc7, MaxSide = 512 }, ProtectBody = false };
    var rawPlan = Planner.PlanMod(scan, rawMask);
    Check("mask-planmod-skips", rawPlan.Textures.Any(t => t.Entry.Role == TexRole.Mask) && !rawPlan.Changes.Any(t => t.Entry.Role == TexRole.Mask),
          string.Join(",", rawPlan.Changes.Select(c => c.Entry.Rel)));
    Check("mask-policy-for-keep", rawMask.PolicyFor(TexRole.Mask) is { Format: TargetFormat.Keep, MaxSide: 0 });

    // ---- Backup folder: chosen by the user, validated ---------------------------------------------------------------
    var fakeMods = Path.Combine(scratch, "XIVMods");
    var fakeGame = Path.Combine(scratch, "FINAL FANTASY XIV - A Realm Reborn");
    var fakeHome = Path.Combine(scratch, "pluginConfigs", "KosHome", "DataCompressor");
    var forbidden = new (string Label, string? Root)[] { ("the Penumbra mod folder", fakeMods), ("the game folder", fakeGame), ("DataCompressor's own folder", fakeHome) };
    string? Place(string? path) => BackupFolder.CheckPlace(path, forbidden);
    Check("folder-none", Place(null) is not null && Place("  ") is not null);
    Check("folder-relative-refused", Place(@"backups\dc")?.Contains("full path") == true, Place(@"backups\dc") ?? "");
    Check("folder-in-mods-refused", Place(Path.Combine(fakeMods, "Backups"))?.Contains("Penumbra mod folder") == true, Place(Path.Combine(fakeMods, "Backups")) ?? "");
    Check("folder-is-mods-refused", Place(fakeMods + Path.DirectorySeparatorChar) is not null && Place(fakeMods.ToUpperInvariant()) is not null);
    Check("folder-in-game-refused", Place(Path.Combine(fakeGame, "game", "x"))?.Contains("game folder") == true);
    Check("folder-in-home-refused", Place(Path.Combine(fakeHome, "staging"))?.Contains("DataCompressor's own folder") == true);
    Check("folder-dotdot-into-mods-refused", Place(Path.Combine(scratch, "other", "..", "XIVMods", "b")) is not null);
    Check("folder-sibling-prefix-ok", Place(fakeMods + "2") is null && Place(Path.Combine(scratch, "DCBackups")) is null, Place(fakeMods + "2") ?? "");
    Check("folder-unknown-root-refused", BackupFolder.CheckPlace(Path.Combine(scratch, "DCBackups"), [("the Penumbra mod folder", null)])?.Contains("unknown") == true);
    var chosen = Path.Combine(scratch, "DCBackups", "new");
    Check("folder-created-and-writable", BackupFolder.Validate(chosen, forbidden) is null && Directory.Exists(chosen) && !Directory.EnumerateFileSystemEntries(chosen).Any());
    var aFile = Path.Combine(scratch, "plainfile");
    File.WriteAllBytes(aFile, [1]);
    Check("folder-cannot-create-refused", BackupFolder.Validate(Path.Combine(aFile, "sub"), forbidden) is not null);
    Check("folder-change-refused-with-backups", BackupFolder.CanChange(3)?.Contains("Restore or forget the 3 backups first") == true, BackupFolder.CanChange(3) ?? "");
    Check("folder-change-one", BackupFolder.CanChange(1)?.Contains("the 1 backup first") == true, BackupFolder.CanChange(1) ?? "");
    Check("folder-change-ok-empty", BackupFolder.CanChange(0) is null);
    var noFolder = new Configuration { BackupFolder = "   " };
    noFolder.Normalize();
    Check("folder-blank-is-none", noFolder.BackupFolder is null && new Configuration().BackupFolder is null);
    Check("compress-needs-folder", BackupFolder.CompressBlock(null)?.Contains("Settings") == true && BackupFolder.CompressBlock(chosen) is null);

    // ---- New installs: Automatic needs a backup folder ----------------------------------------------------------------
    Check("install-off", InstallPolicy.Decide(InstallMode.Off, true).Action == InstallAction.None);
    Check("install-ask", InstallPolicy.Decide(InstallMode.Ask, false) is { Action: InstallAction.Ask, Why: null });
    Check("install-auto", InstallPolicy.Decide(InstallMode.Automatic, true) is { Action: InstallAction.Compress, Why: null });
    var autoNoFolder = InstallPolicy.Decide(InstallMode.Automatic, false);
    Check("install-auto-without-folder-asks", autoNoFolder.Action == InstallAction.Ask && autoNoFolder.Why?.Contains("backup folder") == true, autoNoFolder.Why ?? "");

    // ---- Atomic writes -----------------------------------------------------------------------------------------------
    var target = Path.Combine(scratch, "atomic.bin");
    File.WriteAllBytes(target, [1, 2, 3]);
    AtomicFile.WriteAllBytes(target, [9, 9]);
    Check("atomic-replaced", File.ReadAllBytes(target).SequenceEqual(new byte[] { 9, 9 }) && !File.Exists(target + AtomicFile.TempSuffix));
    Check("atomic-throw-keeps-target", Throws(() => AtomicFile.Write(target, s => { s.WriteByte(7); throw new IOException("disk full"); })) &&
                                       File.ReadAllBytes(target).SequenceEqual(new byte[] { 9, 9 }) && !File.Exists(target + AtomicFile.TempSuffix));
    if (OperatingSystem.IsWindows())
    {
        using (File.Open(target, FileMode.Open, FileAccess.Read, FileShare.Read)) // a reader without delete sharing (like the game)
            Check("atomic-locked-fails-cleanly", Throws(() => AtomicFile.WriteAllBytes(target, [5])) && !File.Exists(target + AtomicFile.TempSuffix));
        Check("atomic-locked-target-intact", File.ReadAllBytes(target).SequenceEqual(new byte[] { 9, 9 }));
    }

    // ---- Backups: back up, record, restore, conflicts, rotation -----------------------------------------------------
    var store = new BackupStore(Path.Combine(scratch, "backups"));
    var bMod = Path.Combine(scratch, "bmod");
    Directory.CreateDirectory(Path.Combine(bMod, "a"));
    var orig = MakeTex(TexFile.B8G8R8A8, 64, 64, 1);
    var bFile = Path.Combine(bMod, "a", "x_d.tex");
    File.WriteAllBytes(bFile, orig);
    var entry = store.EnsureBackup("bmod", "B Mod", bMod, "a/x_d.tex");
    var backupCopy = Path.Combine(store.Root, "bmod", "files", "a", "x_d.tex");
    Check("backup-copy", File.ReadAllBytes(backupCopy).SequenceEqual(orig) && entry.OriginalSize == orig.Length);
    Check("backup-hash", entry.OriginalSha256 == AtomicFile.Sha256(bFile));
    File.WriteAllBytes(bFile, [1, 2, 3, 4]); // our "compressed" output
    store.RecordWritten("bmod", "a/x_d.tex", 4, AtomicFile.Sha256(bFile));
    var again = store.EnsureBackup("bmod", "B Mod", bMod, "A/X_D.TEX");
    Check("backup-first-wins", again.OriginalSha256 == entry.OriginalSha256 && File.ReadAllBytes(backupCopy).SequenceEqual(orig));
    Check("backup-list", store.List() is [{ ModDir: "bmod", Files: 1 }] l && l[0].Bytes == orig.Length);
    var r1 = store.Restore("bmod", bMod, force: false);
    Check("restore-ok", r1.Restored == 1 && r1.Complete && File.ReadAllBytes(bFile).SequenceEqual(orig), string.Join(" | ", r1.Errors.Concat(r1.Conflicts)));
    Check("restore-clears-backup", !Directory.Exists(Path.Combine(store.Root, "bmod")));

    store.EnsureBackup("bmod", "B Mod", bMod, "a/x_d.tex");
    File.WriteAllBytes(bFile, [1, 2, 3, 4]);
    store.RecordWritten("bmod", "a/x_d.tex", 4, AtomicFile.Sha256(bFile));
    File.WriteAllBytes(bFile, [5, 5, 5]); // the mod was updated afterwards
    var r2 = store.Restore("bmod", bMod, force: false);
    Check("restore-conflict-skipped", r2.Restored == 0 && r2.Conflicts.Count == 1 && File.ReadAllBytes(bFile).SequenceEqual(new byte[] { 5, 5, 5 }));
    Check("restore-conflict-keeps-backup", File.Exists(backupCopy));
    var r3 = store.Restore("bmod", bMod, force: true);
    Check("restore-forced", r3.Restored == 1 && File.ReadAllBytes(bFile).SequenceEqual(orig));

    store.EnsureBackup("bmod", "B Mod", bMod, "a/x_d.tex");
    File.Delete(bFile);
    Check("restore-missing-target", store.Restore("bmod", bMod, false).Restored == 1 && File.ReadAllBytes(bFile).SequenceEqual(orig));

    store.EnsureBackup("bmod", "B Mod", bMod, "a/x_d.tex");
    File.WriteAllBytes(backupCopy, [0]); // damaged backup
    var r4 = store.Restore("bmod", bMod, true);
    Check("restore-damaged-refused", r4.Restored == 0 && r4.Errors.Count == 1 && File.ReadAllBytes(bFile).SequenceEqual(orig), string.Join("|", r4.Errors));
    store.Forget("bmod");
    Check("forget", store.List().Count == 0);

    // Per mod: each mod has its own folder and index; forgetting or restoring one leaves the others alone, and a
    // file of the user's own in the chosen folder is never deleted by Forget or the partial clean-up.
    var cMod = Path.Combine(scratch, "cmod");
    Directory.CreateDirectory(cMod);
    File.WriteAllBytes(Path.Combine(cMod, "c_d.tex"), orig);
    File.WriteAllBytes(bFile, orig);
    store.EnsureBackup("bmod", "B Mod", bMod, "a/x_d.tex");
    store.EnsureBackup("cmod", "C Mod", cMod, "c_d.tex");
    Check("per-mod-index", File.Exists(Path.Combine(store.Root, "bmod", "manifest.json")) && File.Exists(Path.Combine(store.Root, "cmod", "manifest.json")) &&
                           store.List().Count == 2);
    var usersOwn = Path.Combine(store.Root, "cmod", "my notes.txt");
    File.WriteAllText(usersOwn, "mine");
    var usersPartial = Path.Combine(store.Root, "my download.partial");
    File.WriteAllText(usersPartial, "mine");
    store.Forget("cmod");
    Check("forget-one-mod-only", store.List() is [{ ModDir: "bmod" }] && File.Exists(usersOwn) && !File.Exists(Path.Combine(store.Root, "cmod", "manifest.json")));
    Check("restore-one-mod-only", store.Restore("bmod", bMod, false).Restored == 1 && store.List().Count == 0 && File.Exists(usersOwn));
    Check("clean-partials-only-backup-files", store.CleanPartials() == 0 && File.Exists(usersPartial));
    AtomicFile.TryDelete(usersOwn);
    AtomicFile.TryDelete(usersPartial);

    Directory.CreateDirectory(Path.Combine(store.Root, "x", "files"));
    File.WriteAllBytes(Path.Combine(store.Root, "x", "files", "y.tex" + BackupStore.PartialSuffix), [1]);
    Check("clean-partials", store.CleanPartials() == 1 && !Directory.EnumerateFiles(store.Root, "*.partial", SearchOption.AllDirectories).Any());
    Check("bad-mod-name-refused", Throws(() => store.EnsureBackup("..", "x", bMod, "a/x_d.tex")));
    Check("bad-rel-refused", Throws(() => store.EnsureBackup("bmod", "x", bMod, "../../escape.tex")));

    var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    var rows = new[]
    {
        new BackupSummary("c", "C", 1, 300, t0, t0.AddDays(3)),
        new BackupSummary("a", "A", 1, 500, t0, t0.AddDays(1)),
        new BackupSummary("b", "B", 1, 400, t0, t0.AddDays(2)),
    };
    Check("prune-oldest-first", BackupStore.PickPrune(rows, 700).Select(b => b.ModDir).SequenceEqual(["a"]));
    Check("prune-two", BackupStore.PickPrune(rows, 299).Select(b => b.ModDir).SequenceEqual(["a", "b", "c"]));
    Check("prune-none", BackupStore.PickPrune(rows, 1200).Count == 0);
    Check("room-ok", BackupStore.CheckRoom(1_000, 1_000, 10_000, 10L << 30, 100) is null);
    Check("room-cap", BackupStore.CheckRoom(9_000, 2_000, 10_000, 10L << 30, 100)?.Contains("cap") == true);
    Check("room-disk", BackupStore.CheckRoom(0, 1L << 30, 100L << 30, 1L << 30, 1L << 20)?.Contains("disk") == true);
    Check("units", Units.Bytes(5_592_512) == "5.3 MB" && Units.Bytes(3L << 30) == "3.00 GB" && Units.Bytes(-2048) == "-2 KB");

    // ---- Apply end to end (fake converter) --------------------------------------------------------------------------
    var staging = Path.Combine(scratch, "staging");
    var aStore = new BackupStore(Path.Combine(scratch, "abackups"));
    var conv = new FakeConverter();
    var aMods = Path.Combine(scratch, "amods");
    void Put(string rel, byte[] data) { var p = Path.Combine(aMods, "AMod", rel.Replace('/', '\\')); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllBytes(p, data); }
    var aDiffuse = MakeTex(TexFile.B8G8R8A8, 256, 256, 1);
    var aNormal = MakeTex(TexFile.Bc7, 512, 512, 10);
    Put("t/a_d.tex", aDiffuse);
    Put("t/a_n.tex", aNormal);
    Put("t/b_d.tex", MakeTex(TexFile.B8G8R8A8, 128, 128, 8));
    File.WriteAllText(Path.Combine(aMods, "AMod", "default_mod.json"), """
        { "Files": { "chara/equipment/e1/texture/v01_c0101e0001_top_d.tex": "t\\a_d.tex",
                     "chara/equipment/e1/texture/v01_c0101e0001_top_n.tex": "t\\a_n.tex",
                     "chara/equipment/e1/texture/v01_c0101e0001_glv_d.tex": "t\\b_d.tex" } }
        """);
    File.WriteAllBytes(Path.Combine(aMods, "AMod", "t", "a_d.tex" + AtomicFile.TempSuffix), [0]); // left by a crash
    var aFolder = Path.Combine(aMods, "AMod");
    var aConfig = new Configuration();
    aConfig.Normalize();
    aConfig.Normal = new RolePolicy { Format = TargetFormat.Keep, MaxSide = 256 };
    var aPlan = Planner.PlanMod(ModScanner.Scan(aMods, "AMod", "A Mod", CancellationToken.None), aConfig);
    Check("apply-plan-3", aPlan.ChangeCount == 3, string.Join(",", aPlan.Textures.Select(t => t.Entry.Rel + ":" + t.Reason)));
    var result = await Applier.ApplyAsync(aPlan, aFolder, aStore, conv, staging, null, CancellationToken.None);
    Check("apply-written-3", result.Written == 3 && result.Failed == 0, string.Join(" | ", result.Files.Select(f => f.Rel + ": " + f.Message)));
    var newD = TexFile.ReadInfo(Path.Combine(aFolder, "t", "a_d.tex"), out _)!;
    Check("apply-diffuse-bc7", newD.Format == TexFile.Bc7 && newD.Width == 256 && newD.IsRegular);
    var newN = TexFile.ReadInfo(Path.Combine(aFolder, "t", "a_n.tex"), out _)!;
    Check("apply-normal-dropped", newN.Format == TexFile.Bc7 && newN.Width == 256 && newN.MipCount == 9);
    Check("apply-normal-bytes-are-old-level-1", File.ReadAllBytes(Path.Combine(aFolder, "t", "a_n.tex")).AsSpan(80).SequenceEqual(aNormal.AsSpan((int)Info(aNormal).SurfaceOffsets[1])));
    Check("apply-saved", result.Saved == aPlan.Saving, $"{result.Saved} vs {aPlan.Saving}");
    Check("apply-temp-cleaned", !File.Exists(Path.Combine(aFolder, "t", "a_d.tex" + AtomicFile.TempSuffix)));
    Check("apply-staging-empty", !Directory.EnumerateFiles(staging).Any());
    var manifest = aStore.Load("AMod")!;
    Check("apply-manifest-3", manifest.Files.Count == 3 && manifest.Files.All(f => f.WrittenSha256 is not null));
    Check("apply-manifest-written-hash", manifest.Files.Single(f => f.Rel == "t/a_d.tex").WrittenSha256 == AtomicFile.Sha256(Path.Combine(aFolder, "t", "a_d.tex")));
    Check("apply-converter-calls", conv.Calls == 2, conv.Calls.ToString());

    // Run again with a smaller size: our own output may be shrunk further; the backup keeps the true original.
    aConfig.Diffuse = new RolePolicy { Format = TargetFormat.Bc7, MaxSide = 128 };
    var aPlan2 = Planner.PlanMod(ModScanner.Scan(aMods, "AMod", "A Mod", CancellationToken.None), aConfig);
    var result2 = await Applier.ApplyAsync(aPlan2, aFolder, aStore, conv, staging, null, CancellationToken.None);
    Check("apply-again", result2.Written == 1 && TexFile.ReadInfo(Path.Combine(aFolder, "t", "a_d.tex"), out _)!.Width == 128,
          string.Join(" | ", result2.Files.Select(f => f.Rel + ": " + f.Message)));
    Check("apply-again-original-kept", File.ReadAllBytes(Path.Combine(aStore.Root, "AMod", "files", "t", "a_d.tex")).SequenceEqual(aDiffuse));

    var restored = aStore.Restore("AMod", aFolder, false);
    Check("apply-restore-all", restored.Restored == 3 && restored.Complete && File.ReadAllBytes(Path.Combine(aFolder, "t", "a_d.tex")).SequenceEqual(aDiffuse) &&
                               File.ReadAllBytes(Path.Combine(aFolder, "t", "a_n.tex")).SequenceEqual(aNormal), string.Join("|", restored.Errors.Concat(restored.Conflicts)));

    // Failures keep the original and make no backup.
    aConfig.Diffuse = new RolePolicy { Format = TargetFormat.Bc7 };
    aConfig.Normal = new RolePolicy();
    var aPlan3 = Planner.PlanMod(ModScanner.Scan(aMods, "AMod", "A Mod", CancellationToken.None), aConfig);
    conv.Mode = FakeConverter.Fault.Throw;
    var r5 = await Applier.ApplyAsync(aPlan3, aFolder, aStore, conv, staging, null, CancellationToken.None);
    Check("fail-throw-kept", r5.Written == 0 && r5.Failed == 2 && File.ReadAllBytes(Path.Combine(aFolder, "t", "a_d.tex")).SequenceEqual(aDiffuse) && aStore.Load("AMod") is null);
    conv.Mode = FakeConverter.Fault.WrongSize;
    var r6 = await Applier.ApplyAsync(aPlan3, aFolder, aStore, conv, staging, null, CancellationToken.None);
    Check("fail-wrong-output-kept", r6.Written == 0 && r6.Files.All(f => f.Message.Contains("not what was planned")) && aStore.Load("AMod") is null,
          string.Join("|", r6.Files.Select(f => f.Message)));
    conv.Mode = FakeConverter.Fault.Larger;
    var r6b = await Applier.ApplyAsync(aPlan3, aFolder, aStore, conv, staging, null, CancellationToken.None);
    Check("fail-not-smaller-kept", r6b.Written == 0 && aStore.Load("AMod") is null, string.Join("|", r6b.Files.Select(f => f.Message)));
    conv.Mode = FakeConverter.Fault.None;

    File.SetLastWriteTimeUtc(Path.Combine(aFolder, "t", "a_d.tex"), DateTime.UtcNow.AddMinutes(1)); // touched after the preview
    var r7 = await Applier.ApplyAsync(aPlan3, aFolder, aStore, conv, staging, null, CancellationToken.None);
    Check("fail-changed-since-preview", r7.Files.Single(f => f.Rel == "t/a_d.tex") is { Written: false } f7 && f7.Message.Contains("changed since"), string.Join("|", r7.Files.Select(f => f.Message)));

    // A newer version of the mod over a file with a backup: refused (its backup would restore the old version).
    var bdPath = Path.Combine(aFolder, "t", "b_d.tex");
    Check("b_d-was-written", aStore.Find("AMod", "t/b_d.tex")?.WrittenSha256 is not null);
    File.WriteAllBytes(bdPath, MakeTex(TexFile.B8G8R8A8, 128, 128, 8).Take(80).Concat(Enumerable.Repeat((byte)0x77, (int)TexFile.ChainBytes(TexFile.B8G8R8A8, 128, 128, 0, 8))).ToArray());
    var aPlan6 = Planner.PlanMod(ModScanner.Scan(aMods, "AMod", "A Mod", CancellationToken.None), aConfig);
    var r8 = await Applier.ApplyAsync(aPlan6, aFolder, aStore, conv, staging, null, CancellationToken.None); // b_d has a backup (from r7) and now new content
    Check("refuse-over-newer-version", r8.Files.Single(f => f.Rel == "t/b_d.tex") is { Written: false } f8 && f8.Message.Contains("older version"),
          string.Join("|", r8.Files.Select(f => f.Rel + ": " + f.Message)));

    using (var cts = new CancellationTokenSource())
    {
        cts.Cancel();
        var cancelled = false;
        try { await Applier.ApplyAsync(aPlan6, aFolder, aStore, conv, staging, null, cts.Token); }
        catch (OperationCanceledException) { cancelled = true; }
        Check("cancel-before-start", cancelled);
    }

    // ---- Optional: real .tex copies (never committed) -------------------------------------------------------------
    var realAt = Array.IndexOf(args, "--real");
    if (realAt >= 0 && realAt + 1 < args.Length && Directory.Exists(args[realAt + 1]))
    {
        var n = 0;
        foreach (var file in Directory.EnumerateFiles(args[realAt + 1], "*.tex"))
        {
            n++;
            var bytes = File.ReadAllBytes(file);
            var info = TexFile.ReadInfo(file, out var err);
            var name = Path.GetFileName(file);
            Check($"real-parse {name}", info is not null, err ?? "");
            if (info is null) continue;
            Console.WriteLine($"  {name}: {TexFile.FormatName(info.Format)} {info.Width}x{info.Height} mips {info.MipCount} (usable {info.UsableMips}) flag {info.MipFlag} array {info.ArraySize} " +
                              $"lod {string.Join(",", info.LodOffsets)} size {bytes.Length} dataEnd {info.DataEnd}");
            // Some writers also store the end of the data in the slot after the last level; compare up to the last level.
            var upTo = 28 + 4 * info.MipCount;
            Check($"real-header-rebuild {name}", !info.IsRegular ||
                  TexFile.BuildHeader(info.Attribute, info.Format, info.Width, info.Height, info.MipCount, info.MipFlag, info.ArraySize, info.LodOffsets)
                         .AsSpan(0, upTo).SequenceEqual(bytes.AsSpan(0, upTo)));
            if (info.IsRegular && info.UsableMips > 1)
            {
                using var ms = new MemoryStream();
                TexFile.WriteWithoutTopMips(file, info, 1, ms);
                var d = ms.ToArray();
                var di = TexFile.Parse(d.AsSpan(0, 80), d.Length, out _)!;
                Check($"real-drop {name}", di.Width == Math.Max(1, info.Width >> 1) && di.IsRegular &&
                      d.AsSpan(80).SequenceEqual(bytes.AsSpan((int)info.SurfaceOffsets[1], (int)(info.DataEnd - info.SurfaceOffsets[1]))));
            }
        }

        Console.WriteLine($"  real files: {n}");
    }
}
finally
{
    try { Directory.Delete(scratch, true); } catch (IOException) { }
}

Console.WriteLine(failures == 0 ? $"DataCompressor: {checks}/{checks} checks passed." : $"DataCompressor: {failures} of {checks} checks FAILED.");
return failures == 0 ? 0 : 1;

/// <summary>Stands in for Penumbra's ConvertTextureFile: writes a regular BC7 .tex of the input's size with a full
/// chain (Penumbra's level count), or a deliberate fault.</summary>
internal sealed class FakeConverter : ITexConverter
{
    public enum Fault { None, Throw, WrongSize, Larger }

    public Fault Mode { get; set; }

    public int Calls { get; private set; }

    public Task ToBc7Async(string input, string output, CancellationToken cancel)
    {
        Calls++;
        cancel.ThrowIfCancellationRequested();
        if (Mode == Fault.Throw)
            throw new InvalidOperationException("Penumbra is not available");
        var info = TexFile.ReadInfo(input, out var error) ?? throw new InvalidDataException(error);
        var w = Mode == Fault.WrongSize ? info.Width / 2 : info.Width;
        var h = Mode == Fault.WrongSize ? info.Height / 2 : info.Height;
        var mips = TexFile.FullChainLevels(w, h);
        var header = TexFile.BuildHeader(TexFile.Texture2D, TexFile.Bc7, w, h, mips, false, 0, [0, 1, 2]);
        using var s = new FileStream(output, FileMode.CreateNew);
        s.Write(header);
        s.Write(new byte[TexFile.ChainBytes(TexFile.Bc7, w, h, 0, mips)]);
        if (Mode == Fault.Larger)
            s.Write(new byte[new FileInfo(input).Length]);
        return Task.CompletedTask;
    }
}
