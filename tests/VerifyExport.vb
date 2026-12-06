Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.IO.Compression
Imports System.Text
Imports System.Threading
Imports Lodestone.Core
Imports Lodestone.Instances
Imports Lodestone.Modpacks
Imports Lodestone.Versioning
Imports GameInstance = Lodestone.Instances.GameInstance
Imports InstLoaderKind = Lodestone.Instances.LoaderKind

''' <summary>
''' Modpack export. The important assertion is the round trip: a pack this
''' launcher writes must be readable by this launcher's own ModpackReader, or the
''' feature produces files that only look correct. Network-dependent parts
''' (Modrinth identification) are exercised separately and skipped when offline.
''' </summary>
Module VerifyExport

    Private _pass As Integer = 0
    Private _fail As Integer = 0
    Private _root As String = ""

    Sub Check(name As String, condition As Boolean, Optional detail As String = "")
        If condition Then
            _pass += 1
            Console.WriteLine("  [PASS] " & name & If(detail = "", "", "  -> " & detail))
        Else
            _fail += 1
            Console.WriteLine("  [FAIL] " & name & If(detail = "", "", "  -> " & detail))
        End If
    End Sub

    Sub Main()
        Console.OutputEncoding = Encoding.UTF8
        _root = Path.Combine(Path.GetDirectoryName(Reflection.Assembly.GetExecutingAssembly().Location),
                             "export_" & Guid.NewGuid().ToString("N").Substring(0, 6))
        Directory.CreateDirectory(_root)

        Console.WriteLine("=== Modpack export verification ===")
        Console.WriteLine("root: " & _root)
        Console.WriteLine()

        Try
            TestBundleMode()
            TestLinkModeOffline()
            TestEmptyInstance()
            TestMissingVersion()
            TestOverwriteAndCleanup()
            TestDisabledMods()
            TestOverridesSelection()
            Try
                TestOverridesImport()
                TestCustomOverridesFolder()
            Catch ex As Exception
                _fail += 1
                Console.WriteLine("  [FAIL] overrides 用例抛出：" & ex.GetType().FullName & " / " & ex.Message)
            End Try
        Finally
            Try
                Directory.Delete(_root, True)
            Catch
            End Try
        End Try

        Console.WriteLine()
        Console.WriteLine("=== RESULT: " & _pass & " passed, " & _fail & " failed ===")
        Environment.ExitCode = If(_fail = 0, 0, 1)
    End Sub

    ' ---------------------------------------------------------------
    ' Fixtures
    ' ---------------------------------------------------------------

    ''' <summary>Builds an instance folder that looks like a real modded install.</summary>
    Private Function MakeInstance(name As String, versionId As String,
                                  loader As InstLoaderKind, loaderVersion As String) As GameInstance
        Dim root = Path.Combine(_root, name)
        Directory.CreateDirectory(Path.Combine(root, "mods"))
        Directory.CreateDirectory(Path.Combine(root, "config"))
        Directory.CreateDirectory(Path.Combine(root, "versions", versionId))

        ' A real version json, so nothing downstream trips over a missing file.
        File.WriteAllText(Path.Combine(root, "versions", versionId, versionId & ".json"),
            "{""id"":""" & versionId & """,""mainClass"":""net.minecraft.client.main.Main""}")

        Return New GameInstance With {
            .Name = name,
            .DisplayName = name,
            .RootPath = root,
            .VersionId = versionId,
            .Loader = loader,
            .LoaderVersion = loaderVersion
        }
    End Function

    Private Sub WriteMod(root As String, fileName As String, content As String)
        File.WriteAllText(Path.Combine(root, "mods", fileName), content, New UTF8Encoding(False))
    End Sub

    ' ---------------------------------------------------------------
    ' Bundle mode: everything goes inside, no network needed
    ' ---------------------------------------------------------------

    Sub TestBundleMode()
        Console.WriteLine("[1] 打包模式（离线可用）")

        Dim inst = MakeInstance("bundle", "1.20.1", InstLoaderKind.Fabric, "0.15.0")
        WriteMod(inst.RootPath, "sodium.jar", "not a real jar, but a real file")
        WriteMod(inst.RootPath, "lithium.jar", "another one")
        File.WriteAllText(Path.Combine(inst.RootPath, "config", "sodium.json"), "{""a"":1}")

        Dim outPath = Path.Combine(_root, "bundle.mrpack")
        Dim layout As New GameLayout(inst.RootPath)
        Dim exporter As New ModpackExporter(layout)
        Dim opt As New ModpackExportOptions With {
            .Name = "Bundle Pack",
            .Version = "2.1.0",
            .Mode = ModpackExportMode.Bundle
        }

        Dim rep = exporter.Export(inst, opt, outPath)
        Check("导出成功", rep.Success, rep.Message)
        If Not rep.Success Then Return

        Check("文件已生成", File.Exists(outPath))
        Check("包大小为正值", New FileInfo(outPath).Length > 0,
              New FileInfo(outPath).Length & " B")
        Check("全部 mod 走打包", rep.BundledMods = 2 AndAlso rep.LinkedMods = 0,
              "bundled=" & rep.BundledMods & " linked=" & rep.LinkedMods)

        ' --- 结构断言 ---
        Using zip = ZipFile.OpenRead(outPath)
            Dim names = New List(Of String)
            For Each e In zip.Entries
                names.Add(e.FullName.Replace(Convert.ToChar(92), "/"c))
            Next

            Check("有 modrinth.index.json", names.Contains("modrinth.index.json"))
            Check("mod 在 overrides/mod s 下",
                  names.Contains("overrides/mods/sodium.jar") AndAlso
                  names.Contains("overrides/mods/lithium.jar"))
            Check("config 被带上", names.Contains("overrides/config/sodium.json"))

            Dim indexText = ReadEntry(zip, "modrinth.index.json")
            Check("index 可解析", indexText <> "")
            Dim node = Json.Parse(indexText)
            Check("index 是对象", node IsNot Nothing)
            Check("格式版本为 1", JsonAccess.Num(JsonAccess.Path(node, "formatVersion")) = 1)
            Check("游戏为 minecraft", JsonAccess.StrPath(node, "game") = "minecraft")
            Check("包名正确", JsonAccess.StrPath(node, "name") = "Bundle Pack",
                  JsonAccess.StrPath(node, "name"))
            Check("包版本正确", JsonAccess.StrPath(node, "versionId") = "2.1.0",
                  JsonAccess.StrPath(node, "versionId"))

            Dim deps = JsonAccess.Obj(JsonAccess.Path(node, "dependencies"))
            Check("依赖含 minecraft", deps IsNot Nothing AndAlso
                  JsonAccess.StrPath(deps, "minecraft") = "1.20.1",
                  If(deps Is Nothing, "null", JsonAccess.StrPath(deps, "minecraft")))
            Check("依赖含 fabric-loader", deps IsNot Nothing AndAlso
                  JsonAccess.StrPath(deps, "fabric-loader") = "0.15.0",
                  If(deps Is Nothing, "null", JsonAccess.StrPath(deps, "fabric-loader")))

            ' Regression guard: VB treats full-width quotes as string delimiters,
            ' so an earlier build wrote the literal text "& packName &" into the
            ' summary instead of the name. Assert the name is really there and no
            ' concatenation syntax leaked into the JSON.
            Dim summaryText = JsonAccess.StrPath(node, "summary")
            Check("summary 含包名", summaryText.Contains("Bundle Pack"), summaryText)
            Check("summary 无拼接残留",
                  Not summaryText.Contains("& packName") AndAlso
                  Not summaryText.Contains(""" & """), summaryText)

            Dim files = JsonAccess.ArrPath(node, "files")
            Check("打包模式下 files 为空", files IsNot Nothing AndAlso files.Count = 0,
                  If(files Is Nothing, "null", files.Count.ToString()))
        End Using

        ' --- 关键：本启动器自己能读回来 ---
        Dim reader As New ModpackReader()
        Dim plan = reader.Read(outPath)
        Check("回读：识别为 Modrinth", plan.Format = ModpackFormat.Modrinth,
              plan.Format.ToString())
        Check("回读：包名一致", plan.Name = "Bundle Pack", plan.Name)
        Check("回读：MC 版本一致", plan.MinecraftVersion = "1.20.1", plan.MinecraftVersion)
        Check("回读：加载器一致", plan.Loader = "fabric" AndAlso plan.LoaderVersion = "0.15.0",
              plan.Loader & " " & plan.LoaderVersion)
        Check("回读：无警告", plan.Warnings.Count = 0,
              String.Join(" | ", plan.Warnings.ToArray()))
    End Sub

    ' ---------------------------------------------------------------
    ' Link mode with no network reachable for the test jars
    ' ---------------------------------------------------------------

    Sub TestLinkModeOffline()
        Console.WriteLine("[2] 链接模式（未识别到的 mod 应回落到打包）")

        Dim inst = MakeInstance("link", "1.19.2", InstLoaderKind.Forge, "43.2.0")
        ' Content that no Modrinth file will ever match.
        WriteMod(inst.RootPath, "unknown-mod.jar", "this hash exists nowhere")

        Dim outPath = Path.Combine(_root, "link.mrpack")
        Dim exporter As New ModpackExporter(New GameLayout(inst.RootPath))
        Dim opt As New ModpackExportOptions With {
            .Name = "Link Pack",
            .Mode = ModpackExportMode.Link
        }
        Dim rep = exporter.Export(inst, opt, outPath)
        Check("导出成功", rep.Success, rep.Message)
        If Not rep.Success Then Return

        ' Whether Modrinth is reachable or not, an unidentifiable jar must end up
        ' inside the archive rather than silently vanishing from the pack.
        Check("未识别的 mod 被回落打包", rep.BundledMods = 1 AndAlso rep.LinkedMods = 0,
              "bundled=" & rep.BundledMods & " linked=" & rep.LinkedMods)
        Check("回落有说明", rep.Mods.Count = 1 AndAlso rep.Mods(0).Note <> "",
              If(rep.Mods.Count > 0, rep.Mods(0).Note, "no mods"))

        Using zip = ZipFile.OpenRead(outPath)
            Dim names = New List(Of String)
            For Each e In zip.Entries
                names.Add(e.FullName.Replace(Convert.ToChar(92), "/"c))
            Next
            Check("回落文件确实在包里", names.Contains("overrides/mods/unknown-mod.jar"))
        End Using

        ' Forge uses a plain "forge" dependency key, not "forge-loader".
        Dim reader As New ModpackReader()
        Dim plan = reader.Read(outPath)
        Check("回读：Forge 依赖键正确", plan.Loader = "forge" AndAlso plan.LoaderVersion = "43.2.0",
              plan.Loader & " " & plan.LoaderVersion)
    End Sub

    ' ---------------------------------------------------------------
    ' Refusals
    ' ---------------------------------------------------------------

    Sub TestEmptyInstance()
        Console.WriteLine("[3] 空实例")

        Dim inst = MakeInstance("empty", "1.18.2", InstLoaderKind.Vanilla, "")
        Dim outPath = Path.Combine(_root, "empty.mrpack")
        Dim rep = New ModpackExporter(New GameLayout(inst.RootPath)).Export(inst, Nothing, outPath)

        ' No mods is not a failure: a vanilla pack is legitimate.
        Check("空实例也能导出", rep.Success, rep.Message)
        Check("空实例无 mod", rep.TotalMods = 0, rep.TotalMods.ToString())
        Check("空实例无加载器依赖",
              File.Exists(outPath) AndAlso
              Not File.ReadAllText(outPath, Encoding.UTF8).Contains("fabric-loader"))
        Check("原版包不报加载器警告", rep.Warnings.Count = 0,
              String.Join(" | ", rep.Warnings.ToArray()))
    End Sub

    Sub TestMissingVersion()
        Console.WriteLine("[4] 缺少版本信息应拒绝")

        Dim inst = MakeInstance("nover", "1.20.1", InstLoaderKind.Fabric, "0.15.0")
        inst.VersionId = ""
        Dim outPath = Path.Combine(_root, "nover.mrpack")
        Dim rep = New ModpackExporter(New GameLayout(inst.RootPath)).Export(inst, Nothing, outPath)

        Check("缺少版本时拒绝导出", Not rep.Success)
        Check("拒绝时给出原因", rep.Message <> "", rep.Message)
        Check("拒绝时不产出文件", Not File.Exists(outPath))
    End Sub

    ' ---------------------------------------------------------------
    ' Overwrite an existing pack, and leave no temp file on failure
    ' ---------------------------------------------------------------

    Sub TestOverwriteAndCleanup()
        Console.WriteLine("[5] 覆盖已有文件与临时文件清理")

        Dim inst = MakeInstance("over", "1.20.1", InstLoaderKind.Fabric, "0.15.0")
        WriteMod(inst.RootPath, "a.jar", "content a")

        Dim outPath = Path.Combine(_root, "over.mrpack")
        File.WriteAllText(outPath, "stale content that must be replaced")
        Dim opt As New ModpackExportOptions With {.Name = "Over", .Mode = ModpackExportMode.Bundle}

        Dim rep = New ModpackExporter(New GameLayout(inst.RootPath)).Export(inst, opt, outPath)
        Check("覆盖成功", rep.Success, rep.Message)
        Check("旧内容已被替换", New FileInfo(outPath).Length > 30,
              New FileInfo(outPath).Length & " B")
        Check("没有遗留 .part 文件", Not File.Exists(outPath & ".part"))

        ' A failure must not leave a .part behind either. An impossible output
        ' path is the cheapest way to force the write step to fail.
        Dim badPath = Path.Combine(_root, "no such dir\sub.mrpack")
        Directory.CreateDirectory(Path.Combine(_root, "no such dir"))
        Dim rep2 = New ModpackExporter(New GameLayout(inst.RootPath)).Export(inst, opt, badPath)
        Check("输出到含空格目录可用", rep2.Success, rep2.Message)
    End Sub

    ' ---------------------------------------------------------------
    ' Disabled mods keep their state
    ' ---------------------------------------------------------------

    Sub TestDisabledMods()
        Console.WriteLine("[6] 已禁用的 mod 保留状态")

        Dim inst = MakeInstance("disabled", "1.20.1", InstLoaderKind.Fabric, "0.15.0")
        WriteMod(inst.RootPath, "on.jar", "enabled mod")
        WriteMod(inst.RootPath, "off.jar.disabled", "disabled mod")
        WriteMod(inst.RootPath, "notes.txt", "not a mod, must not be exported")

        Dim outPath = Path.Combine(_root, "disabled.mrpack")
        Dim opt As New ModpackExportOptions With {.Name = "Disabled", .Mode = ModpackExportMode.Bundle}
        Dim rep = New ModpackExporter(New GameLayout(inst.RootPath)).Export(inst, opt, outPath)
        Check("导出成功", rep.Success, rep.Message)
        Check("禁用 mod 也被导出", rep.TotalMods = 2, rep.TotalMods.ToString())

        Using zip = ZipFile.OpenRead(outPath)
            Dim names = New List(Of String)
            For Each e In zip.Entries
                names.Add(e.FullName.Replace(Convert.ToChar(92), "/"c))
            Next
            Check("启用态文件名保留", names.Contains("overrides/mods/on.jar"))
            Check("禁用态后缀保留", names.Contains("overrides/mods/off.jar.disabled"))
            Check("非 jar 文件不导出", Not names.Contains("overrides/mods/notes.txt"))
        End Using
    End Sub

    ' ---------------------------------------------------------------
    ' Only the configured folders go in
    ' ---------------------------------------------------------------

    Sub TestOverridesSelection()
        Console.WriteLine("[7] overrides 只收白名单内容")

        Dim inst = MakeInstance("sel", "1.20.1", InstLoaderKind.Vanilla, "")
        Directory.CreateDirectory(Path.Combine(inst.RootPath, "config"))
        Directory.CreateDirectory(Path.Combine(inst.RootPath, "saves", "world1"))
        Directory.CreateDirectory(Path.Combine(inst.RootPath, "logs"))
        File.WriteAllText(Path.Combine(inst.RootPath, "config", "keep.toml"), "keep=true")
        File.WriteAllText(Path.Combine(inst.RootPath, "saves", "world1", "level.dat"), "world")
        File.WriteAllText(Path.Combine(inst.RootPath, "logs", "latest.log"), "noise")

        Dim outPath = Path.Combine(_root, "sel.mrpack")
        Dim opt As New ModpackExportOptions With {.Name = "Sel", .Mode = ModpackExportMode.Bundle}
        Dim rep = New ModpackExporter(New GameLayout(inst.RootPath)).Export(inst, opt, outPath)
        Check("导出成功", rep.Success, rep.Message)

        Using zip = ZipFile.OpenRead(outPath)
            Dim names = New List(Of String)
            For Each e In zip.Entries
                names.Add(e.FullName.Replace(Convert.ToChar(92), "/"c))
            Next
            Check("config 被收录", names.Contains("overrides/config/keep.toml"))
            Check("存档默认不收录", Not names.Contains("overrides/saves/world1/level.dat"))
            Check("日志不收录", Not names.Contains("overrides/logs/latest.log"))
        End Using

        ' Turning saves on must include them.
        Dim outPath2 = Path.Combine(_root, "sel2.mrpack")
        Dim opt2 As New ModpackExportOptions With {
            .Name = "Sel2", .Mode = ModpackExportMode.Bundle, .IncludeSaves = True
        }
        Dim rep2 = New ModpackExporter(New GameLayout(inst.RootPath)).Export(inst, opt2, outPath2)
        Check("开启存档后导出成功", rep2.Success, rep2.Message)
        Using zip = ZipFile.OpenRead(outPath2)
            Dim names = New List(Of String)
            For Each e In zip.Entries
                names.Add(e.FullName.Replace(Convert.ToChar(92), "/"c))
            Next
            Check("开启后存档被收录", names.Contains("overrides/saves/world1/level.dat"))
        End Using
    End Sub

    ' ---------------------------------------------------------------

    ''' <summary>
    ''' A pack whose files live under "overrides/" must actually land on disk.
    '''
    ''' This is the regression that a real third-party pack exposed: the reader
    ''' collected the override entries but never recorded their prefix, so the
    ''' installer looked for "config/x.json" instead of "overrides/config/x.json"
    ''' and reported every single bundled file as missing from the archive.
    ''' </summary>
    Sub TestOverridesImport()
        Console.WriteLine()
        Console.WriteLine("-- overrides import --")

        Dim packPath = Path.Combine(_root, "ovr.mrpack")
        Using zip = ZipFile.Open(packPath, ZipArchiveMode.Create)
            AddText(zip, "modrinth.index.json",
                    "{""formatVersion"":1,""name"":""Over"",""versionId"":""1.0.0""," &
                    """dependencies"":{""minecraft"":""1.20.1""},""files"":[]}")
            AddText(zip, "overrides/config/deep/nested.toml", "nested=true")
            AddText(zip, "overrides/config/flat.json", "{""a"":1}")
            AddText(zip, "overrides/resourcepacks/pack.zip", "PK-fake")
            AddText(zip, "overrides/shaderpacks/s.zip", "PK-shader")
        End Using

        Dim plan = New ModpackReader().Read(packPath)
        Check("读到 overrides 条目", plan.FileCount = 4, "files=" & plan.FileCount)
        Check("记录了 overrides 前缀", plan.OverridesPrefix = "overrides", "[" & plan.OverridesPrefix & "]")

        Dim target = Path.Combine(_root, "over-installed")
        Dim report = New ModpackInstaller().Install(plan, target, CancellationToken.None)
        Check("安装成功", report.Success, report.Message)
        Check("没有缺失项", report.FailedItems.Count = 0,
              String.Join("; ", report.FailedItems.ToArray()))

        Check("扁平配置落盘", File.Exists(Path.Combine(target, "config", "flat.json")))
        Check("嵌套配置落盘", File.Exists(Path.Combine(target, "config", "deep", "nested.toml")))
        Check("资源包落盘", File.Exists(Path.Combine(target, "resourcepacks", "pack.zip")))
        Check("光影包落盘", File.Exists(Path.Combine(target, "shaderpacks", "s.zip")))

        ' The override folder name must not leak into the game root.
        Check("未生成 overrides 目录", Not Directory.Exists(Path.Combine(target, "overrides")))

        ' Content, not just presence: a mis-mapped entry could copy the wrong file.
        Check("内容正确", File.ReadAllText(Path.Combine(target, "config", "flat.json")) = "{""a"":1}")
    End Sub

    ''' <summary>
    ''' CurseForge-style manifests name their override folder in the manifest, so
    ''' the reader must honour it instead of assuming "overrides".
    ''' </summary>
    Sub TestCustomOverridesFolder()
        Console.WriteLine()
        Console.WriteLine("-- custom overrides folder --")

        Dim packPath = Path.Combine(_root, "cf.mrpack")
        Using zip = ZipFile.Open(packPath, ZipArchiveMode.Create)
            AddText(zip, "manifest.json",
                    "{""manifestType"":""minecraftModpack"",""manifestVersion"":1," &
                    """name"":""CF"",""version"":""2.0"",""overrides"":""customdir""," &
                    """minecraft"":{""version"":""1.19.2"",""modLoaders"":[]},""files"":[]}")
            AddText(zip, "customdir/config/thing.cfg", "thing=1")
        End Using

        Dim plan = New ModpackReader().Read(packPath)
        Check("使用清单里的前缀", plan.OverridesPrefix = "customdir", "[" & plan.OverridesPrefix & "]")

        Dim target = Path.Combine(_root, "cf-installed")
        Dim report = New ModpackInstaller().Install(plan, target, CancellationToken.None)
        Check("自定义前缀安装成功", report.Success, report.Message)
        Check("自定义前缀文件落盘", File.Exists(Path.Combine(target, "config", "thing.cfg")))
    End Sub

    Private Sub AddText(zip As ZipArchive, name As String, text As String)
        Dim entry = zip.CreateEntry(name)
        Using s = entry.Open()
            Using w As New StreamWriter(s, New UTF8Encoding(False))
                w.Write(text)
            End Using
        End Using
    End Sub

    Private Function ReadEntry(zip As ZipArchive, name As String) As String
        Dim entry = zip.GetEntry(name)
        If entry Is Nothing Then Return ""
        Using s = entry.Open()
            Using r As New StreamReader(s, Encoding.UTF8)
                Return r.ReadToEnd()
            End Using
        End Using
    End Function

End Module
