Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.IO.Compression
Imports System.Text
Imports System.Text.RegularExpressions

Namespace Crash

    ''' <summary>
    ''' One mod that the log points at.
    ''' </summary>
    Public Class ModCulprit
        ''' <summary>Mod id as the loader knows it, e.g. "create" or "jei".</summary>
        Public Property ModId As String = ""
        ''' <summary>Human name when it could be resolved, else the id.</summary>
        Public Property DisplayName As String = ""
        ''' <summary>The jar this mod came from, when the mods folder was scanned.</summary>
        public Property JarPath As String = ""
        ''' <summary>0-100. How sure the analyser is that this mod is involved.</summary>
        Public Property Score As Integer = 0
        ''' <summary>The log lines that pointed here, trimmed.</summary>
        Public Property Evidence As New List(Of String)
        ''' <summary>What this mod is accused of, in one sentence.</summary>
        Public Property Reason As String = ""

        Public Overrides Function ToString() As String
            Dim name = If(String.IsNullOrEmpty(DisplayName), ModId, DisplayName)
            If name = ModId Then Return name & " (" & Score & "%）"
            Return name & " (" & ModId & ", " & Score & "%)"
        End Function
    End Class

    Public Class ModAttributionResult
        Public Property Culprits As New List(Of ModCulprit)
        ''' <summary>Mods present in the folder but not accused; useful when nothing matched.</summary>
        Public Property ScannedMods As Integer = 0
        Public Property Message As String = ""

        Public ReadOnly Property HasCulprit As Boolean
            Get
                Return Culprits.Count > 0
            End Get
        End Property

        ''' <summary>Highest-scoring mod, or Nothing.</summary>
        Public Function Top() As ModCulprit
            If Culprits.Count = 0 Then Return Nothing
            Dim best = Culprits(0)
            For Each c In Culprits
                If c.Score > best.Score Then best = c
            Next
            Return best
        End Function
    End Class

    ''' <summary>
    ''' Works out WHICH mod caused a crash, not just what kind of crash it was.
    '''
    ''' CrashAnalyzer answers "this is a missing dependency"; that leaves the user
    ''' grepping a 2000-line log for a mod id. This class does the grep: it pulls
    ''' mod ids out of the stack trace, the loader's own diagnostics and the mixin
    ''' messages, then cross-references the mods folder so a name can be shown
    ''' instead of a slug.
    '''
    ''' The evidence is deliberately weighted rather than boolean: a class name
    ''' under "Caused by" is a far stronger signal than the mod appearing in a
    ''' mixin warning, and a mod that merely happens to be installed must not be
    ''' blamed for an unrelated crash.
    ''' </summary>
    Public Class ModAttributor

        ''' <summary>
        ''' Loader-generated markers that name the offending mod directly. These
        ''' are formatted by the loader, so the mod id is right there and the case
        ''' is nearly closed.
        ''' </summary>
        Private Shared ReadOnly DirectMarkers As String() = {
            "Mod Resolution failed", "Missing or unsupported mandatory dependencies",
            "Missing dependency", "requires .* which is missing",
            "Found duplicate mod", "Duplicate mods found",
            "Mod .* (requires|needs) ", "Failed to load mod",
            "mod\.id", "Exception loading mod", "Error loading class"
        }

        ''' <summary>
        ''' Scans a crash log (or the launcher's own log) and returns the mods it
        ''' implicates, best first.
        ''' </summary>
        ''' <param name="logText">Full log text.</param>
        ''' <param name="modsDirectory">
        ''' The instance mods folder. When given, jar names and mod metadata are
        ''' used to turn ids into readable names. Pass "" to skip.
        ''' </param>
        Public Function Attribute(logText As String, Optional modsDirectory As String = "") As ModAttributionResult

            Dim result As New ModAttributionResult()
            If String.IsNullOrWhiteSpace(logText) Then
                result.Message = "没有日志可分析"
                Return result
            End If

            Dim known As List(Of ModFileInfo) = Nothing
            If Not String.IsNullOrWhiteSpace(modsDirectory) Then
                known = ScanMods(modsDirectory)
                result.ScannedMods = known.Count
            Else
                known = New List(Of ModFileInfo)()
            End If

            Dim lines = logText.Replace(Convert.ToChar(13).ToString(), "").Split(Convert.ToChar(10))
            Dim byKey As New Dictionary(Of String, ModCulprit)(StringComparer.OrdinalIgnoreCase)

            ' --- 1. mod ids the loader names outright ---------------------
            For i As Integer = 0 To lines.Length - 1
                Dim line = lines(i)
                If String.IsNullOrWhiteSpace(line) Then Continue For

                ' "missing dependency" lines name TWO mods: the one that is
                ' missing and the one that asked for it. Only the asker is
                ' actionable — the user cannot install "flywheel" by deleting
                ' anything, they fix it by installing the missing jar or
                ' removing create. So the requester gets the higher score.
                For Each m As Match In Regex.Matches(line,
                        "Mod ID:\s*['""]([a-z0-9_\-]{2,40})['""]\s*,\s*Requested by:\s*['""]([a-z0-9_\-]{2,40})['""]",
                        RegexOptions.IgnoreCase)
                    ' Group 1 is the missing prerequisite: record it at low
                    ' weight so it still appears in the report as "install this".
                    AddCulprit(byKey, m.Groups(1).Value, 40, line, "缺失的前置模组")
                    ' Group 2 is the mod that requires it: that is the culprit.
                    AddCulprit(byKey, m.Groups(2).Value, 85, line, "这个模组缺少前置，无法加载")
                Next

                Dim direct = MatchDirectMarker(line)
                If direct <> "" Then
                    AddCulprit(byKey, direct, 70, line, "加载器直接指出了这个模组")
                End If

                ' "modid: xxx" / "'xxx'" / "modid xxx" appear in loader messages.
                For Each m As Match In Regex.Matches(line, "\bmodid['""]?\s*[:=]\s*['""]?([a-z0-9_\-]{2,40})",
                                                      RegexOptions.IgnoreCase)
                    AddCulprit(byKey, m.Groups(1).Value, 65, line, "日志里作为 modid 出现")
                Next

                For Each m As Match In Regex.Matches(line, "Found duplicate mod[: ]+([a-z0-9_\-]{2,40})",
                                                      RegexOptions.IgnoreCase)
                    AddCulprit(byKey, m.Groups(1).Value, 80, line, "重复安装")
                Next

                ' Mixin failures name the config, which is derived from the mod id.
                For Each m As Match In Regex.Matches(line, "([a-z0-9_\-]{2,40})\.mixins?\.json",
                                                      RegexOptions.IgnoreCase)
                    AddCulprit(byKey, m.Groups(1).Value, 60, line, "mixin 配置来自这个模组")
                Next

                ' "from mod ears" — the loader's mixin warning suffix.
                For Each m As Match In Regex.Matches(line, "from mod ([a-z0-9_\-]{2,40})",
                                                      RegexOptions.IgnoreCase)
                    AddCulprit(byKey, m.Groups(1).Value, 45, line, "相关 mixin 警告")
                Next
            Next

            ' --- 2. stack frames and package prefixes --------------------
            ' A trace like
            '   at com.simibubi.create.foundation... 
            ' or
            '   Caused by: java.lang.NoSuchMethodError ... create:create@0.5.1
            ' points at a mod's own package. Package names are matched against the
            ' jars on disk rather than guessed, because "com.example" alone says
            ' nothing.
            Dim packages = CollectPackages(known)
            For i As Integer = 0 To lines.Length - 1
                Dim line = lines(i)
                If String.IsNullOrWhiteSpace(line) Then Continue For
                If Not (line.TrimStart().StartsWith("at ") OrElse
                        line.Contains("Caused by:") OrElse
                        line.Contains("NoClassDefFoundError") OrElse
                        line.Contains("ClassNotFoundException") OrElse
                        line.Contains("NoSuchMethodError") OrElse
                        line.Contains("NoSuchFieldError")) Then
                    Continue For
                End If

                ' Longest matching prefix wins. A frame can sit under both a mod's
                ' root package and its own sub-package, and naming the more
                ' specific one is the difference between "Sodium" and "Sodium
                ' Extra" when both are installed.
                Dim bestPkg = ""
                Dim bestMod = ""
                For Each pkg In packages
                    If pkg.Key.Length <= bestPkg.Length Then Continue For
                    If line.IndexOf(pkg.Key, StringComparison.OrdinalIgnoreCase) >= 0 Then
                        bestPkg = pkg.Key
                        bestMod = pkg.Value
                    End If
                Next
                If bestMod <> "" Then
                    AddCulprit(byKey, bestMod, 55, line, "异常堆栈里有这个模组的包")
                End If
            Next

            ' --- 3. jar file names --------------------------------------
            ' The loader prints the jar path on several failure paths, and users
            ' paste "mods/xxx.jar" into issues constantly.
            For i As Integer = 0 To lines.Length - 1
                Dim line = lines(i)
                For Each known1 In known
                    If line.IndexOf(known1.JarName, StringComparison.OrdinalIgnoreCase) >= 0 Then
                        AddCulprit(byKey, known1.ModId, 50, line, "日志里出现了这个模组的 jar 文件名")
                    End If
                Next
            Next

            ' --- 4. deduplicate, resolve names, score -------------------
            Dim list As New List(Of ModCulprit)()
            For Each kv In byKey
                Dim c = kv.Value
                Dim info = FindInfo(known, c.ModId)
                If info IsNot Nothing Then
                    If String.IsNullOrEmpty(c.DisplayName) Then c.DisplayName = info.DisplayName
                    If String.IsNullOrEmpty(c.JarPath) Then c.JarPath = info.JarPath
                End If
                If c.Score > 100 Then c.Score = 100
                ' Two independent signals matter more than one twice: cap the sum
                ' so a mod cannot reach 100% purely by being mentioned a lot.
                c.Score = Math.Min(95, c.Score + (c.Evidence.Count - 1) * 5)
                list.Add(c)
            Next

            list.Sort(Function(a, b) b.Score.CompareTo(a.Score))

            ' Keep only plausible candidates. Everything below 40 is noise from a
            ' mod that merely appears somewhere in the log.
            For Each c In list
                If c.Score >= 40 Then result.Culprits.Add(c)
            Next
            ' Ten names is already unusable; keep the strongest few.
            If result.Culprits.Count > 8 Then
                result.Culprits.RemoveRange(8, result.Culprits.Count - 8)
            End If

            If result.Culprits.Count = 0 Then
                result.Message = If(result.ScannedMods > 0,
                                    "日志里没有指向具体模组的证据（扫描了 " & result.ScannedMods & " 个模组）",
                                    "日志里没有指向具体模组的证据")
            Else
                Dim top = result.Top()
                result.Message = "最可能是 " & top.ToString() & "： " & top.Reason
            End If
            Return result
        End Function

        ' ------------------------------------------------------------------

        ''' <summary>One installed mod discovered by scanning the folder.</summary>
        Public Class ModFileInfo
            Public Property ModId As String = ""
            Public Property DisplayName As String = ""
            Public Property JarName As String = ""
            Public Property JarPath As String = ""
            ''' <summary>Top-level packages the jar declares, e.g. com/simibubi/create.</summary>
            Public Property Packages As New List(Of String)
        End Class

        ''' <summary>
        ''' Reads <c>mods/*.jar</c> and pulls the mod id, display name and package
        ''' prefixes out of each jar.
        '''
        ''' The id lives in META-INF/neoforge.mods.toml (NeoForge),
        ''' META-INF/mods.toml (Forge) or fabric.mod.json (Fabric), and the
        ''' package prefixes are the top two or three directory levels of the
        ''' class entries. Both are cheap to read: only the entry table is touched,
        ''' never the class bytes.
        ''' </summary>
        Public Shared Function ScanMods(modsDirectory As String) As List(Of ModFileInfo)
            Dim out As New List(Of ModFileInfo)()
            If String.IsNullOrWhiteSpace(modsDirectory) Then Return out
            If Not Directory.Exists(modsDirectory) Then Return out

            Dim files As String()
            Try
                files = Directory.GetFiles(modsDirectory, "*.jar")
            Catch
                Return out
            End Try

            For Each filePath In files
                Dim info As New ModFileInfo With {
                    .JarName = Path.GetFileName(filePath),
                    .JarPath = filePath
                }
                Try
                    Using zip = ZipFile.OpenRead(filePath)
                        ' --- metadata ---
                        Dim toml = ReadEntryText(zip, "META-INF/neoforge.mods.toml")
                        If toml = "" Then toml = ReadEntryText(zip, "META-INF/mods.toml")
                        If toml <> "" Then
                            info.ModId = FirstTomlValue(toml, "modId")
                            info.DisplayName = FirstTomlValue(toml, "displayName")
                        End If
                        If String.IsNullOrEmpty(info.ModId) Then
                            Dim fabric = ReadEntryText(zip, "fabric.mod.json")
                            If fabric <> "" Then
                                info.ModId = FirstJsonValue(fabric, "id")
                                Dim nm = FirstJsonValue(fabric, "name")
                                If nm <> "" Then info.DisplayName = nm
                            End If
                        End If

                        ' --- package prefixes ---
                        ' Every .class entry contributes its first two or three
                        ' path segments. Two segments is the safe minimum: one is
                        ' "com" and identifies nothing.
                        Dim seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
                        For Each e In zip.Entries
                            Dim n = e.FullName
                            If Not n.EndsWith(".class", StringComparison.OrdinalIgnoreCase) Then Continue For
                            If n.EndsWith("module-info.class", StringComparison.OrdinalIgnoreCase) Then Continue For
                            Dim parts = n.Split("/"c)
                            If parts.Length < 4 Then Continue For
                            ' Skip the metadata and the shaded-library roots that
                            ' would otherwise blame the mod for a bundled library.
                            If parts(0) = "META-INF" OrElse parts(0) = "assets" OrElse
                               parts(0) = "data" OrElse parts(0) = "META-INF" Then Continue For
                            Dim pkg = parts(0) & "." & parts(1)
                            If parts.Length >= 5 Then pkg = pkg & "." & parts(2)
                            If seen.Add(pkg) Then info.Packages.Add(pkg)
                        Next
                    End Using
                Catch
                    ' A broken jar is itself a crash cause, but it cannot be
                    ' attributed by name; skip it here.
                End Try

                If String.IsNullOrEmpty(info.ModId) Then
                    ' Fall back to the file name so the mod can still be named.
                    info.ModId = Path.GetFileNameWithoutExtension(info.JarName)
                End If
                If String.IsNullOrEmpty(info.DisplayName) Then info.DisplayName = info.ModId
                ' Cap the package list: a fat jar can declare thousands and the
                ' matching loop is per-line.
                If info.Packages.Count > 40 Then info.Packages.RemoveRange(40, info.Packages.Count - 40)
                out.Add(info)
            Next
            Return out
        End Function

        ''' <summary>
        ''' Map of package prefix -> mod id, for stack-trace matching.
        '''
        ''' Only unambiguous prefixes survive. Sodium and Sodium Extra both live
        ''' under net.caffeinemc.mods, and keeping the first one seen meant a
        ''' crash inside Sodium Extra also nominated Sodium as a second culprit
        ''' with the same evidence. A prefix two jars claim identifies neither.
        ''' </summary>
        Private Shared Function CollectPackages(mods As List(Of ModFileInfo)) As Dictionary(Of String, String)
            Dim owners As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
            Dim ambiguous As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)

            For Each m In mods
                For Each pkg In m.Packages
                    Dim existing As String = Nothing
                    If owners.TryGetValue(pkg, existing) Then
                        If Not String.Equals(existing, m.ModId, StringComparison.OrdinalIgnoreCase) Then
                            ambiguous.Add(pkg)
                        End If
                    Else
                        owners(pkg) = m.ModId
                    End If
                Next
            Next

            For Each pkg In ambiguous
                owners.Remove(pkg)
            Next
            Return owners
        End Function

        Private Shared Function FindInfo(mods As List(Of ModFileInfo), modId As String) As ModFileInfo
            For Each m In mods
                If String.Equals(m.ModId, modId, StringComparison.OrdinalIgnoreCase) Then Return m
            Next
            ' Jar-name fallback: "create-0.5.1.jar" answers to "create".
            For Each m In mods
                If m.JarName.StartsWith(modId & "-", StringComparison.OrdinalIgnoreCase) OrElse
                   m.JarName.StartsWith(modId & "_", StringComparison.OrdinalIgnoreCase) Then
                    Return m
                End If
            Next
            Return Nothing
        End Function

        ''' <summary>The mod id a loader diagnostic names on this line, or "".</summary>
        Private Shared Function MatchDirectMarker(line As String) As String
            ' Shapes seen in real logs:
            '   net.neoforged.fml.ModLoadingException: Mod Resolution failed
            '   Mod create requires flywheel 0.6.9 or above
            '   Missing or unsupported mandatory dependencies:
            '       Mod ID: 'flywheel', Requested by: 'create', ...
            '   Exception loading mod bettercombat
            For Each pattern In New String() {
                "Exception loading mod\s+['""]?([a-z0-9_\-]{2,40})",
                "Failed to load mod\s+['""]?([a-z0-9_\-]{2,40})",
                "Mod\s+['""]?([a-z0-9_\-]{2,40})['""]?\s+(requires|needs)\s",
                "Error loading class.*?\bmod[: ]+['""]?([a-z0-9_\-]{2,40})"
            }
                Dim m = Regex.Match(line, pattern, RegexOptions.IgnoreCase)
                If m.Success Then Return m.Groups(1).Value
            Next
            Return ""
        End Function

        Private Shared Sub AddCulprit(byKey As Dictionary(Of String, ModCulprit), modId As String,
                                      score As Integer, line As String, reason As String)
            If String.IsNullOrWhiteSpace(modId) Then Return
            Dim id = modId.Trim().ToLowerInvariant()
            ' Two-character ids are almost always noise ("id", "at").
            If id.Length < 2 Then Return
            ' The loader itself is not a mod the user can remove.
            If id = "minecraft" OrElse id = "neoforge" OrElse id = "forge" OrElse
               id = "fabricloader" OrElse id = "fabric" OrElse id = "java" OrElse
               id = "mixin" OrElse id = "mixinextras" Then Return

            Dim c As ModCulprit = Nothing
            If Not byKey.TryGetValue(id, c) Then
                c = New ModCulprit With {.ModId = id, .Score = 0}
                byKey(id) = c
            End If
            If score > c.Score Then
                c.Score = score
                c.Reason = reason
            End If
            Dim trimmed = line.Trim()
            If trimmed.Length > 220 Then trimmed = trimmed.Substring(0, 220)
            If c.Evidence.Count < 4 AndAlso Not c.Evidence.Contains(trimmed) Then
                c.Evidence.Add(trimmed)
            End If
        End Sub

        ' ------------------------------------------------------------------
        ' tiny metadata readers — no XML/JSON library needed for two fields
        ' ------------------------------------------------------------------

        Private Shared Function ReadEntryText(zip As ZipArchive, name As String) As String
            Dim e = zip.GetEntry(name)
            If e Is Nothing Then Return ""
            Try
                Using s = e.Open()
                    Using r As New StreamReader(s, Encoding.UTF8)
                        ' Metadata files are small; a hard cap prevents a hostile
                        ' or corrupt entry from being read into memory.
                        Dim buf(16384) As Char
                        Dim n = r.ReadBlock(buf, 0, buf.Length)
                        If n <= 0 Then Return ""
                        Return New String(buf, 0, n)
                    End Using
                End Using
            Catch
                Return ""
            End Try
        End Function

        ''' <summary>First <c>key="value"</c> in TOML text.</summary>
        Private Shared Function FirstTomlValue(toml As String, key As String) As String
            Dim m = Regex.Match(toml, "^\s*" & Regex.Escape(key) & "\s*=\s*[""']([^""']*)[""']",
                                RegexOptions.Multiline Or RegexOptions.IgnoreCase)
            If m.Success Then Return m.Groups(1).Value.Trim()
            Return ""
        End Function

        ''' <summary>First <c>"key": "value"</c> in JSON text.</summary>
        Private Shared Function FirstJsonValue(json As String, key As String) As String
            ' Built with Convert.ToChar(34) rather than literal quote runs: VB has
            ' no backslash escape, so a pattern full of doubled quotes becomes
            ' unreadable and one miscount ends the string early (BC30648).
            Dim q = Convert.ToChar(34).ToString()
            Dim pattern = q & Regex.Escape(key) & q & "\s*:\s*" & q & "([^" & q & "]*)" & q
            Dim m = Regex.Match(json, pattern, RegexOptions.IgnoreCase)
            If m.Success Then Return m.Groups(1).Value.Trim()
            Return ""
        End Function

    End Class

End Namespace
