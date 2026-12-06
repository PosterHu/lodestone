Imports System
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.Text
Imports System.Threading
Imports Lodestone.Core
Imports Lodestone.Downloads
Imports Lodestone.Launching
Imports Lodestone.Tasks
Imports Lodestone.Versioning

Namespace Installer

    ''' <summary>One OptiFine release from the BMCLAPI version list.</summary>
    Public Class OptiFineBuild
        Public Property MinecraftVersion As String = ""
        Public Property Patch As String = ""
        Public Property Type As String = ""
        Public Property FileName As String = ""
        ''' <summary>Forge version this build requires, or "" when incompatible.</summary>
        Public Property RequiredForgeVersion As String = ""
        Public Property IsPreview As Boolean = False
        Public Property DisplayName As String = ""
        ''' <summary>Instance name convention, e.g. 1.20.4-OptiFine_HD_U_I6.</summary>
        Public Property InstanceName As String = ""
    End Class

    ''' <summary>
    ''' OptiFine has two install paths and which one applies depends on the
    ''' Minecraft version:
    '''
    '''   modern (1.14+, or any version with a "w" in the id) — the jar is a real
    '''   installer that must be executed against a prepared game root.
    '''
    '''   legacy (1.13 and older) — the jar is just a library; a hand-written
    '''   version JSON with the OptiFineTweaker is enough.
    '''
    ''' Modern installs run in a temporary root so a half-finished install cannot
    ''' corrupt the real one; only the produced files are copied back.
    ''' </summary>
    Public Class OptiFineInstaller

        Private Const BmclList As String = "https://bmclapi2.bangbang93.com/optifine/versionList"
        Private Const BmclBase As String = "https://bmclapi2.bangbang93.com/optifine"

        Private ReadOnly _layout As GameLayout
        Private ReadOnly _downloader As Downloader
        Private ReadOnly _java As JavaSelector

        Public Property ProcessTimeoutMs As Integer = 600000

        Public Sub New(layout As GameLayout, Optional downloader As Downloader = Nothing,
                       Optional javaSelector As JavaSelector = Nothing)
            If layout Is Nothing Then Throw New ArgumentNullException(NameOf(layout))
            _layout = layout
            _downloader = If(downloader, New Downloader())
            _java = javaSelector
        End Sub

        ''' <summary>Every OptiFine build published by BMCLAPI.</summary>
        Public Function GetBuilds(Optional cancellation As CancellationToken = Nothing) As List(Of OptiFineBuild)
            Dim result As New List(Of OptiFineBuild)
            Dim body = HttpText.TryGet(BmclList, cancellation)
            If String.IsNullOrEmpty(body) Then Return result

            Dim root As Object = Nothing
            Try
                root = Json.Parse(body)
            Catch
                Return result
            End Try

            Dim items = JsonAccess.Arr(root)
            If items Is Nothing Then Return result

            For Each node In items
                Dim mc = JsonAccess.StrPath(node, "mcversion")
                Dim patch = JsonAccess.StrPath(node, "patch")
                Dim kind = JsonAccess.StrPath(node, "type")
                Dim fileName = JsonAccess.StrPath(node, "filename")
                If String.IsNullOrEmpty(mc) OrElse String.IsNullOrEmpty(fileName) Then Continue For

                Dim forge = JsonAccess.StrPath(node, "forge").Replace("Forge ", "").Replace("#", "")
                If forge.Contains("N/A") Then forge = ""

                Dim display = (mc & kind.Replace("HD_U", "").Replace("_", " ") & " " & patch).Replace(".0 ", " ")
                Dim instName = mc & "-OptiFine_" &
                               (kind & " " & patch).Replace(".0 ", " ").Replace(" ", "_").Replace(mc & "_", "")

                result.Add(New OptiFineBuild With {
                    .MinecraftVersion = mc,
                    .Patch = patch,
                    .Type = kind,
                    .FileName = fileName,
                    .RequiredForgeVersion = forge,
                    .IsPreview = patch.ToLowerInvariant().Contains("pre"),
                    .DisplayName = display,
                    .InstanceName = instName
                })
            Next

            Return result
        End Function

        Public Function GetBuildsFor(mcVersion As String,
                                     Optional cancellation As CancellationToken = Nothing) As List(Of OptiFineBuild)
            Dim filtered As New List(Of OptiFineBuild)
            For Each b In GetBuilds(cancellation)
                If String.Equals(b.MinecraftVersion, mcVersion, StringComparison.OrdinalIgnoreCase) Then filtered.Add(b)
            Next
            Return filtered
        End Function

        ''' <summary>
        ''' True when the build needs the real installer executed. The test is
        ''' a "w" in the id, or a data version at or above 1.14.
        ''' </summary>
        Public Shared Function IsModern(mcVersion As String) As Boolean
            If String.IsNullOrEmpty(mcVersion) Then Return False
            If mcVersion.Contains("w") Then Return True

            ' 1.14 == drop 1400. Compare major.minor numerically.
            Dim parts = mcVersion.Split("."c)
            If parts.Length < 2 Then Return False
            Dim minor As Integer
            If Not Integer.TryParse(parts(1).Split("-"c)(0), minor) Then Return False
            Return minor >= 14
        End Function

        ''' <summary>Direct download URLs for the OptiFine jar, mirror first.</summary>
        Public Function GetDownloadUrls(build As OptiFineBuild) As List(Of String)
            Dim urls As New List(Of String)

            Dim mc = build.MinecraftVersion
            If mc = "1.8" OrElse mc = "1.9" Then mc &= ".0"

            Dim tail = build.DisplayName.Replace(build.MinecraftVersion & " ", "")
            If build.IsPreview Then
                urls.Add(BmclBase & "/" & mc & "/HD_U_" & tail.Replace(" ", "/"))
            Else
                urls.Add(BmclBase & "/" & mc & "/HD_U/" & tail)
            End If

            ' Official site hides the file behind an ad page; the mirror is
            ' canonical for third-party launchers, so we stop there rather than
            ' scraping HTML that changes without notice.
            Return urls
        End Function

        ''' <summary>Install one build. Dispatches to modern or legacy path.</summary>
        Public Function Install(build As OptiFineBuild, cancellation As CancellationToken,
                                Optional onProgress As Action(Of Double, String) = Nothing) As LoaderInstallReport

            If build Is Nothing Then Throw New ArgumentNullException(NameOf(build))

            Dim report As New LoaderInstallReport With {
                .Kind = LoaderKind.OptiFine,
                .MinecraftVersion = build.MinecraftVersion,
                .LoaderVersion = build.Patch,
                .VersionId = build.InstanceName
            }

            If Not File.Exists(_layout.VersionJsonPath(build.MinecraftVersion)) Then
                report.Message = "请先安装原版 " & build.MinecraftVersion
                report.FailedItems.Add("缺少原版版本 JSON：" & _layout.VersionJsonPath(build.MinecraftVersion))
                Return report
            End If

            ' Scratch inside the game root, not %TEMP%: sandboxed hosts may deny
            ' %TEMP% to child processes (same constraint LoaderInstaller works
            ' around), while the game root is always writable by definition.
            Dim work As String = Path.Combine(_layout.Root, "lodestone_of_" & Guid.NewGuid().ToString("N").Substring(0, 8))
            Directory.CreateDirectory(work)

            Try
                Notify(onProgress, 0.02, "获取 OptiFine 下载地址")
                Dim urls = GetDownloadUrls(build)
                Dim jarPath = Path.Combine(work, build.FileName)

                Dim item As New DownloadItem(urls(0), jarPath) With {.SkipIfExists = False}
                ' No SizeHint: the real installer jar varies from ~300 KB (old
                ' legacy builds) to ~7 MB (modern ones), and a hard size check
                ' against one number rejects every other build. The downloaded
                ' file's role is verified by running it, not by its length.
                Notify(onProgress, 0.05, "下载 OptiFine " & build.Patch)
                Dim dl = _downloader.Download(item, cancellation)
                If Not dl.Success Then
                    report.Message = "OptiFine 下载失败：" & dl.ErrorMessage
                    report.FailedItems.Add(dl.ErrorMessage)
                    Return report
                End If

                Notify(onProgress, 0.55, "下载完成，准备安装")
                Dim ok As Boolean
                If IsModern(build.MinecraftVersion) Then
                    ok = InstallModern(build, jarPath, work, cancellation, onProgress, report)
                Else
                    ok = InstallLegacy(build, jarPath, cancellation, onProgress, report)
                End If

                If ok Then
                    report.Success = True
                    report.VersionJsonPath = _layout.VersionJsonPath(build.InstanceName)
                    report.Message = "OptiFine " & build.Patch & " 安装完成：" & build.InstanceName
                End If
            Catch ex As Exception
                report.Message = "OptiFine 安装失败：" & ex.Message
                report.FailedItems.Add(ex.ToString())
            Finally
                Try
                    Directory.Delete(work, True)
                Catch
                End Try
            End Try

            Return report
        End Function

        ''' <summary>
        ''' Modern path: build a throwaway .minecraft tree, run the installer in
        ''' headless QUIET mode against it, then copy only the produced files back.
        '''
        ''' Two details decide whether this works at all:
        '''  - OptiFine resolves the game directory as %APPDATA%\.minecraft on
        '''    Windows and ignores -Duser.home, so APPDATA is redirected to the
        '''    scratch tree. Without it the installer writes into the real
        '''    %APPDATA%\.minecraft and this launcher never sees the output.
        '''  - The installer's only console mode is the literal argument QUIET.
        '''    Without it main() opens InstallerFrame and waits for a click, which
        '''    hangs forever on a headless launcher. QUIET still calls
        '''    JOptionPane at the end, so -Djava.awt.headless=true turns that
        '''    final dialog into an exception *after* the files are written --
        '''    hence exit code 1 is accepted when the version json exists.
        ''' </summary>
        Private Function InstallModern(build As OptiFineBuild, jarPath As String, work As String,
                                       cancellation As CancellationToken,
                                       onProgress As Action(Of Double, String),
                                       report As LoaderInstallReport) As Boolean

            Dim mc = build.MinecraftVersion
            ' One level up from the version json: the installer appends ".minecraft".
            Dim appData As String = Path.Combine(work, "root")
            Dim scratch As String = Path.Combine(appData, ".minecraft")
            Dim vanillaDir = Path.Combine(scratch, "versions", mc)
            Directory.CreateDirectory(vanillaDir)

            ' The installer resolves the vanilla version from its own tree, so
            ' both the JSON and the jar must be present there.
            File.Copy(_layout.VersionJsonPath(mc), Path.Combine(vanillaDir, mc & ".json"), True)
            Dim vanillaJar = _layout.VersionJarPath(mc)
            If File.Exists(vanillaJar) Then
                File.Copy(vanillaJar, Path.Combine(vanillaDir, mc & ".jar"), True)
            Else
                report.FailedItems.Add("原版 jar 缺失，OptiFine 安装器可能失败：" & vanillaJar)
            End If

            WriteLauncherProfiles(scratch)

            Notify(onProgress, 0.6, "选择 Java 运行时")
            Dim runtime = SelectJava(mc)
            If runtime Is Nothing Then
                report.Message = "未找到可用的 Java，无法运行 OptiFine 安装器"
                report.FailedItems.Add("JavaSelector 没有可用运行时")
                Return False
            End If

            Notify(onProgress, 0.65, "运行 OptiFine 安装器")
            Dim args = "-Djava.awt.headless=true -Djava.io.tmpdir=""" & scratch & """" &
                       " -Duser.home=""" & appData & """" &
                       " -cp """ & jarPath & """ optifine.Installer QUIET"
            Dim outcome = RunProcess(runtime.ExePath, args, appData, cancellation,
                                     Sub(pct, msg) Notify(onProgress, 0.65 + pct * 0.25, msg),
                                     Sub(env)
                                         env("APPDATA") = appData
                                     End Sub)

            report.InstallerLog = outcome.Output

            ' Copy every version folder the installer produced. This is checked
            ' before the exit code: a headless run ends with a HeadlessException
            ' thrown by the closing dialog, and the files are already on disk.
            Dim producedRoot = Path.Combine(scratch, "versions")
            Dim copied = 0
            If Directory.Exists(producedRoot) Then
                For Each dir In Directory.GetDirectories(producedRoot)
                    Dim name = Path.GetFileName(dir)
                    If String.Equals(name, mc, StringComparison.OrdinalIgnoreCase) Then Continue For
                    Dim dest = _layout.VersionDir(name)
                    Directory.CreateDirectory(dest)
                    For Each f In Directory.GetFiles(dir)
                        File.Copy(f, Path.Combine(dest, Path.GetFileName(f)), True)
                    Next
                    For Each child In Directory.GetDirectories(dir)
                        CopyDirectory(child, Path.Combine(dest, Path.GetFileName(child)))
                    Next
                    copied += 1
                    If String.IsNullOrEmpty(report.VersionId) Then report.VersionId = name
                Next
            End If

            ' Libraries and mods the installer drops outside versions/.
            CopyIfExists(Path.Combine(scratch, "libraries"), _layout.LibrariesDir)
            CopyIfExists(Path.Combine(scratch, "mods"), Path.Combine(_layout.Root, "mods"))

            If copied = 0 Then
                Dim tail = TailLines(outcome.Output, 5)
                If Not String.IsNullOrEmpty(tail) Then report.FailedItems.Add(tail)
                report.Message = "OptiFine 安装器执行失败（退出码 " & outcome.ExitCode & "）"
                Return False
            End If

            Notify(onProgress, 1.0, "OptiFine " & build.Patch & " 安装完成")
            Return True
        End Function

        ''' <summary>
        ''' Legacy path: the OptiFine jar is dropped into libraries and a JSON with
        ''' the tweaker is written. No process runs.
        ''' </summary>
        Private Function InstallLegacy(build As OptiFineBuild, jarPath As String,
                                       cancellation As CancellationToken,
                                       onProgress As Action(Of Double, String),
                                       report As LoaderInstallReport) As Boolean

            Dim mc = build.MinecraftVersion
            Dim versionId = build.InstanceName
            Dim versionDir = _layout.VersionDir(versionId)
            Directory.CreateDirectory(versionDir)

            ' Library coordinates: optifine:OptiFine:<version>. The OptiFine_ and
            ' preview_ prefixes are stripped for the version token.
            Dim token = Path.GetFileNameWithoutExtension(build.FileName).
                        Replace("OptiFine_", "").Replace("preview_", "")
            Dim libDir = Path.Combine(_layout.LibrariesDir, "optifine", "OptiFine", token)
            Directory.CreateDirectory(libDir)
            Dim libName = build.FileName.Replace("OptiFine_", "OptiFine-").Replace("preview_", "")
            File.Copy(jarPath, Path.Combine(libDir, libName), True)

            Notify(onProgress, 0.8, "写入版本 JSON")

            ' Old versions use minecraftArguments; 1.13+ uses arguments.game.
            Dim vanilla = Nothing
            Try
                vanilla = Json.Parse(File.ReadAllText(_layout.VersionJsonPath(mc)))
            Catch
            End Try

            Dim isOldJson = vanilla IsNot Nothing AndAlso
                            Not String.IsNullOrEmpty(JsonAccess.StrPath(vanilla, "minecraftArguments"))

            Dim sb As New StringBuilder()
            sb.Append("{")
            sb.Append("""id"":""" & Escape(versionId) & """,")
            sb.Append("""inheritsFrom"":""" & Escape(mc) & """,")
            sb.Append("""type"":""release"",")
            sb.Append("""libraries"":[")
            sb.Append("{""name"":""optifine:OptiFine:" & Escape(token) & """},")
            sb.Append("{""name"":""net.minecraft:launchwrapper:1.12""}")
            sb.Append("],")
            sb.Append("""mainClass"":""net.minecraft.launchwrapper.Launch"",""")

            If isOldJson Then
                Dim baseArgs = JsonAccess.StrPath(vanilla, "minecraftArguments")
                sb.Append("""minimumLauncherVersion"":18,")
                sb.Append("""minecraftArguments"":""" & Escape(baseArgs) & " --tweakClass optifine.OptiFineTweaker""")
            Else
                sb.Append("""minimumLauncherVersion"":21,")
                sb.Append("""arguments"":{""game"":[""--tweakClass"",""optifine.OptiFineTweaker""]}")
            End If

            sb.Append("}")

            File.WriteAllText(_layout.VersionJsonPath(versionId), sb.ToString(), New UTF8Encoding(False))

            Notify(onProgress, 1.0, "OptiFine " & build.Patch & " 安装完成")
            Return True
        End Function

        Private Function SelectJava(mcVersion As String) As JavaRuntime
            If _java Is Nothing Then Return Nothing
            Return _java.SelectRuntime(mcVersion)
        End Function

        ''' <summary>Minimal launcher_profiles.json; OptiFine refuses to run without it.</summary>
        Private Shared Sub WriteLauncherProfiles(root As String)
            Dim profilesPath = IO.Path.Combine(root, "launcher_profiles.json")
            If File.Exists(profilesPath) Then Return
            Try
                File.WriteAllText(profilesPath,
                    "{""profiles"":{},""settings"":{""enableSnapshots"":false},""version"":3}",
                    New UTF8Encoding(False))
            Catch
            End Try
        End Sub

        Private Shared Sub CopyIfExists(source As String, target As String)
            Try
                If Not Directory.Exists(source) Then Return
                CopyDirectory(source, target)
            Catch
            End Try
        End Sub

        Private Shared Sub CopyDirectory(source As String, target As String)
            Directory.CreateDirectory(target)
            For Each f In Directory.GetFiles(source)
                File.Copy(f, Path.Combine(target, Path.GetFileName(f)), True)
            Next
            For Each d In Directory.GetDirectories(source)
                CopyDirectory(d, Path.Combine(target, Path.GetFileName(d)))
            Next
        End Sub

        Private Shared Sub Notify(onProgress As Action(Of Double, String), pct As Double, message As String)
            If onProgress IsNot Nothing Then onProgress(pct, message)
        End Sub

        Private Shared Function TailLines(text As String, count As Integer) As String
            If String.IsNullOrWhiteSpace(text) Then Return ""
            Dim lines = text.Replace(Convert.ToChar(13), Convert.ToChar(10)).Split(Convert.ToChar(10))
            Dim picked As New List(Of String)
            For i = lines.Length - 1 To 0 Step -1
                Dim t = lines(i).Trim()
                If t.Length = 0 Then Continue For
                picked.Insert(0, t)
                If picked.Count >= count Then Exit For
            Next
            Return String.Join(" / ", picked.ToArray())
        End Function

        Private Shared Function Escape(value As String) As String
            If value Is Nothing Then Return ""
            Dim sb As New StringBuilder(value.Length + 8)
            For Each ch In value
                Select Case ch
                    Case """"c
                        sb.Append("\""")
                    Case "\"c
                        sb.Append("\\")
                    Case Convert.ToChar(10)
                        sb.Append("\n")
                    Case Convert.ToChar(13)
                        sb.Append("\r")
                    Case Convert.ToChar(9)
                        sb.Append("\t")
                    Case Else
                        sb.Append(ch)
                End Select
            Next
            Return sb.ToString()
        End Function

        ' ------------------------------------------------------------------
        ' Process helper (kept local: LoaderInstaller's is private)
        ' ------------------------------------------------------------------

        Private Class ProcessOutcome
            Public Property Success As Boolean = False
            Public Property ExitCode As Integer = -1
            Public Property Output As String = ""
        End Class

        Private Function RunProcess(exe As String, arguments As String, workDir As String,
                                    cancellation As CancellationToken,
                                    onLine As Action(Of Double, String),
                                    Optional configureEnv As Action(Of System.Collections.Specialized.StringDictionary) = Nothing) As ProcessOutcome

            Dim outcome As New ProcessOutcome()
            Dim log As New StringBuilder()

            Dim info As New ProcessStartInfo() With {
                .FileName = exe,
                .Arguments = arguments,
                .WorkingDirectory = workDir,
                .UseShellExecute = False,
                .CreateNoWindow = True,
                .RedirectStandardOutput = True,
                .RedirectStandardError = True
            }
            If configureEnv IsNot Nothing Then configureEnv(info.EnvironmentVariables)

            Using proc As New Process()
                proc.StartInfo = info
                Dim gate As New Object()

                AddHandler proc.OutputDataReceived,
                    Sub(sender, e)
                        If e.Data Is Nothing Then Return
                        SyncLock gate
                            AppendLog(log, e.Data)
                        End SyncLock
                        If onLine IsNot Nothing Then onLine(0.5, e.Data)
                    End Sub
                AddHandler proc.ErrorDataReceived,
                    Sub(sender, e)
                        If e.Data Is Nothing Then Return
                        SyncLock gate
                            AppendLog(log, e.Data)
                        End SyncLock
                        If onLine IsNot Nothing Then onLine(0.5, e.Data)
                    End Sub

                Try
                    proc.Start()
                Catch ex As Exception
                    outcome.Output = "启动进程失败：" & ex.Message
                    Return outcome
                End Try

                proc.BeginOutputReadLine()
                proc.BeginErrorReadLine()

                Dim waited As Integer = 0
                While Not proc.WaitForExit(500)
                    waited += 500
                    If cancellation.IsCancellationRequested Then
                        Try
                            proc.Kill()
                        Catch
                        End Try
                        outcome.Output = log.ToString()
                        Return outcome
                    End If
                    If ProcessTimeoutMs > 0 AndAlso waited >= ProcessTimeoutMs Then
                        Try
                            proc.Kill()
                        Catch
                        End Try
                        outcome.Output = log.ToString()
                        outcome.ExitCode = -2
                        Return outcome
                    End If
                End While

                proc.WaitForExit()
                SyncLock gate
                    outcome.Output = log.ToString()
                End SyncLock
                outcome.ExitCode = proc.ExitCode
                outcome.Success = proc.ExitCode = 0
            End Using

            Return outcome
        End Function

        Private Shared Sub AppendLog(log As StringBuilder, line As String)
            If log.Length > 65536 Then
                log.Remove(0, log.Length - 32768)
            End If
            log.AppendLine(line)
        End Sub

        ''' <summary>Install as a weighted task step.</summary>
        Public Function CreateInstallTask(build As OptiFineBuild, cancellation As CancellationToken) As GameTask
            Return New ActionTask("安装 OptiFine " & build.Patch, cancellation,
                Sub(report) Install(build, cancellation, report))
        End Function

    End Class

End Namespace
