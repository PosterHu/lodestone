Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Text
Imports System.Threading
Imports Lodestone.Core
Imports Lodestone.Downloads
Imports Lodestone.Versioning
Imports Lodestone.Installer

Module VerifyLoader

    Dim failures As Integer = 0

    Sub Check(name As String, condition As Boolean, Optional detail As String = "")
        If condition Then
            Console.WriteLine("  PASS  " & name & If(detail <> "", "  (" & detail & ")", ""))
        Else
            failures += 1
            Console.WriteLine("  FAIL  " & name & If(detail <> "", "  (" & detail & ")", ""))
        End If
    End Sub

    Sub Main()
        Console.OutputEncoding = Encoding.UTF8

        Console.WriteLine("[1] JSON 序列化往返")
        Dim original = "{""id"":""1.20.4"",""n"":42,""ok"":true,""arr"":[1,2.5,""x""],""nested"":{""a"":null},""esc"":""say \""hi\""\n\t\\ done""}"
        Dim parsed = Json.Parse(original)
        Check("解析成功", parsed IsNot Nothing)
        Dim serialized = JsonAccess.Serialize(parsed)
        Check("序列化非空", serialized.Length > 0)
        Dim reparsed = Json.Parse(serialized)
        Check("可再解析", reparsed IsNot Nothing, serialized.Length & " 字节")

        Dim d1 = JsonAccess.Obj(parsed)
        Dim d2 = JsonAccess.Obj(reparsed)
        Check("id 保持", JsonAccess.StrPath(d2, "id") = "1.20.4", JsonAccess.StrPath(d2, "id"))
        Check("数字保持", JsonAccess.Num(JsonAccess.Path(d2, "n")) = 42)
        Check("布尔保持", JsonAccess.BoolPath(d2, "ok"))
        Check("数组长度保持", JsonAccess.ArrPath(d2, "arr").Count = 3)
        Check("数组小数保持", JsonAccess.Num(JsonAccess.ArrPath(d2, "arr")(1)) = 2.5)
        Check("null 保持", JsonAccess.Path(d2, "nested", "a") Is Nothing)
        Check("转义往返", JsonAccess.StrPath(d2, "esc") = "say ""hi""" & Convert.ToChar(10) & Convert.ToChar(9) & "\ done",
              JsonAccess.StrPath(d2, "esc").Replace(Convert.ToChar(10), "\n").Replace(Convert.ToChar(9), "\t"))
        Console.WriteLine("      输出样例: " & serialized)

        Console.WriteLine()
        Console.WriteLine("[2] NeoForge 版本匹配")
        Check("21.1.9 -> 1.21.1", LoaderInstaller.NeoForgeMatchesMinecraft("21.1.9", "1.21.1"))
        Check("20.4.237 -> 1.20.4", LoaderInstaller.NeoForgeMatchesMinecraft("20.4.237", "1.20.4"))
        Check("20.2.86 -> 1.20.2", LoaderInstaller.NeoForgeMatchesMinecraft("20.2.86", "1.20.2"))
        Check("21.1.9 不匹配 1.20.4", Not LoaderInstaller.NeoForgeMatchesMinecraft("21.1.9", "1.20.4"))
        Check("20.6.x 不匹配 1.20.1", Not LoaderInstaller.NeoForgeMatchesMinecraft("20.6.119", "1.20.1"))

        Console.WriteLine()
        Console.WriteLine("[3] 网络：Fabric 真实版本列表")
        Dim root = Path.Combine(Path.GetDirectoryName(Reflection.Assembly.GetExecutingAssembly().Location), "vloader_" & Guid.NewGuid().ToString("N").Substring(0, 8))
        Dim layout As New GameLayout(root)
        Directory.CreateDirectory(layout.VersionsDir)
        Dim installer As New LoaderInstaller(layout)
        Dim ct = CancellationToken.None

        Dim builds = installer.GetLoaderBuilds(LoaderKind.Fabric, "1.20.4", ct)
        Check("拿到 Fabric 构建", builds.Count > 0, builds.Count & " 个")

        If builds.Count > 0 Then
            Dim build = builds(0)
            Check("加载器版本非空", Not String.IsNullOrEmpty(build.LoaderVersion), build.LoaderVersion)
            Console.WriteLine("      最新: " & build.LoaderVersion & " (" & build.Branch & ")")

            Console.WriteLine()
            Console.WriteLine("[4] 网络 + 磁盘：Fabric profile 安装")
            ' 需要原版版本 JSON 作为父级
            Dim parentJson = layout.VersionJsonPath("1.20.4")
            Directory.CreateDirectory(Path.GetDirectoryName(parentJson))
            File.WriteAllText(parentJson, "{""id"":""1.20.4"",""mainClass"":""net.minecraft.client.main.Main""}")

            Dim report = installer.Install(build, ct, Sub(pct, msg) Console.WriteLine("      " & pct.ToString("F0") & "% " & msg))
            Check("安装成功", report.Success, report.Message)
            Check("版本 ID 已生成", Not String.IsNullOrEmpty(report.VersionId), report.VersionId)
            Check("JSON 已落盘", File.Exists(report.VersionJsonPath))

            If File.Exists(report.VersionJsonPath) Then
                Dim written = Json.ParseObject(File.ReadAllText(report.VersionJsonPath))
                Check("id 正确", JsonAccess.StrPath(written, "id") = report.VersionId)
                Check("inheritsFrom 指向原版", JsonAccess.StrPath(written, "inheritsFrom") = "1.20.4",
                      JsonAccess.StrPath(written, "inheritsFrom"))
                Check("mainClass 存在", Not String.IsNullOrEmpty(JsonAccess.StrPath(written, "mainClass")),
                      JsonAccess.StrPath(written, "mainClass"))
                Dim libs = JsonAccess.ArrPath(written, "libraries")
                Check("libraries 无损保留", libs IsNot Nothing AndAlso libs.Count > 0,
                      If(libs Is Nothing, "0", libs.Count.ToString()) & " 个")
            End If
        End If

        Console.WriteLine()
        Console.WriteLine("[5] 缺少原版时拒绝安装")
        Dim orphan = installer.Install(New LoaderBuild With {.Kind = LoaderKind.Fabric, .MinecraftVersion = "9.9.9", .LoaderVersion = "0.15.0"}, ct)
        Check("正确拒绝", Not orphan.Success, orphan.Message)

        Console.WriteLine()
        Console.WriteLine("[6] Quilt 版本列表")
        Dim quilt = installer.GetLoaderBuilds(LoaderKind.Quilt, "1.20.4", ct)
        Console.WriteLine("      Quilt 构建数: " & quilt.Count & If(quilt.Count > 0, "，最新 " & quilt(0).LoaderVersion, " (接口可能不可达)"))

        Console.WriteLine()
        Console.WriteLine("[7] Forge 版本列表")
        Dim forge = installer.GetLoaderBuilds(LoaderKind.Forge, "1.20.4", ct)
        Check("拿到 Forge 构建", forge.Count > 0, forge.Count & " 个")
        If forge.Count > 0 Then
            Dim f = forge(forge.Count - 1)
            Console.WriteLine("      样例: " & f.LoaderVersion & " -> " & f.InstallerUrl)
            Check("安装器 URL 已构造", f.InstallerUrl.Contains("installer.jar"), f.InstallerUrl)
        End If

        Console.WriteLine()
        Console.WriteLine("[8] Native 解压")
        Dim zipPath = Path.Combine(root, "natives_test.jar")
        Dim targetsDir = Path.Combine(root, "natives_out")
        CreateTestJar(zipPath)
        Dim ex As New NativesExtractor()
        Dim written2 = ex.ExtractJar(zipPath, targetsDir)
        Check("解压出 lwjgl.dll", written2.Any(Function(x) x.EndsWith("lwjgl.dll", StringComparison.OrdinalIgnoreCase)), written2.Count & " 个文件")
        Check("跳过 META-INF", Not written2.Any(Function(x) x.Contains("META-INF")))
        Check("文件真实存在", File.Exists(Path.Combine(targetsDir, "lwjgl.dll")))

        Try
            Directory.Delete(root, True)
        Catch
        End Try

        Console.WriteLine()
        If failures = 0 Then
            Console.WriteLine("=== 全部通过 ===")
            Environment.ExitCode = 0
        Else
            Console.WriteLine("=== " & failures & " 项失败 ===")
            Environment.ExitCode = 1
        End If
    End Sub

    ''' <summary>Build a minimal jar with one native plus a META-INF entry.</summary>
    Sub CreateTestJar(path As String)
        Using fs As New FileStream(path, FileMode.Create)
            Using zip As New System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Create)
                Dim e1 = zip.CreateEntry("lwjgl.dll")
                Using s = e1.Open()
                    Dim bytes = Encoding.ASCII.GetBytes("fake native")
                    s.Write(bytes, 0, bytes.Length)
                End Using

                Dim e2 = zip.CreateEntry("META-INF/MANIFEST.MF")
                Using s = e2.Open()
                    Dim bytes = Encoding.ASCII.GetBytes("Manifest-Version: 1.0")
                    s.Write(bytes, 0, bytes.Length)
                End Using

                Dim e3 = zip.CreateEntry("sub/nested.txt")
                Using s = e3.Open()
                    Dim bytes = Encoding.ASCII.GetBytes("nested")
                    s.Write(bytes, 0, bytes.Length)
                End Using
            End Using
        End Using
    End Sub

End Module
