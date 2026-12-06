Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions

Namespace Crash

    Public Enum CrashCause
        Unknown = 0
        JavaVersion = 1
        JavaMissing = 2
        OutOfMemory = 3
        ModConflict = 4
        ModMissingDependency = 5
        WrongModLoader = 6
        MissingLibrary = 7
        GraphicsDriver = 8
        OpenGlNotSupported = 9
        AccessViolation = 10
        DuplicateMod = 11
        CorruptJar = 12
        ForgeFailed = 13
        ConfigBroken = 14
    End Enum

    Public Enum Confidence
        Guess = 0
        Likely = 1
        Certain = 2
    End Enum

    ''' <summary>A single piece of evidence pulled out of the log.</summary>
    Public Class CrashEvidence

        Public Property Tier As Integer
        Public Property Pattern As String
        Public Property MatchedText As String
        Public Property LineNumber As Integer

        Public Overrides Function ToString() As String
            Return "T" & Tier & " [" & Pattern & "] " & MatchedText
        End Function

    End Class

    ''' <summary>
    ''' One rule: a regex plus what it means and what to tell the user.
    ''' Keeping them as data makes the list extendable without touching analysis
    ''' logic.
    ''' </summary>
    Public Class CrashRule

        Public Property Cause As CrashCause
        Public Property Tier As Integer = 1
        Public Property Pattern As String = ""
        Public Property Confidence As Confidence = Confidence.Likely
        ''' <summary>Short headline shown first.</summary>
        Public Property Title As String = ""
        ''' <summary>What the user should do.</summary>
        Public Property Advice As String = ""
        ''' <summary>When set, the rule only fires if this also matches the log.</summary>
        Public Property RequiresPattern As String = ""

        Private _regex As Regex
        Private _required As Regex

        Public ReadOnly Property Regex As Regex
            Get
                If _regex Is Nothing Then _regex = New Regex(Pattern, RegexOptions.IgnoreCase Or RegexOptions.Compiled)
                Return _regex
            End Get
        End Property

        Public Function RequiresOk(logText As String) As Boolean
            If String.IsNullOrEmpty(RequiresPattern) Then Return True
            If _required Is Nothing Then _required = New Regex(RequiresPattern, RegexOptions.IgnoreCase Or RegexOptions.Compiled)
            Return _required.IsMatch(logText)
        End Function

    End Class

    Public Class CrashReport

        Public Property Cause As CrashCause = CrashCause.Unknown
        Public Property Confidence As Confidence = Confidence.Guess
        Public Property Title As String = ""
        Public Property Advice As String = ""
        Public Property Evidence As New List(Of CrashEvidence)
        Public Property ExitCode As Integer = 0
        Public Property AnalyzedLines As Integer = 0
        Public Property LogPath As String = ""

        ''' <summary>
        ''' The mods this crash points at, best first. Empty when the log contains
        ''' no mod-specific evidence, or when attribution was not run.
        ''' </summary>
        Public Property ModCulprits As New List(Of ModCulprit)

        Public ReadOnly Property HasAnswer As Boolean
            Get
                Return Cause <> CrashCause.Unknown
            End Get
        End Property

        ''' <summary>The single most likely mod, or Nothing.</summary>
        Public ReadOnly Property LikelyMod As ModCulprit
            Get
                If ModCulprits Is Nothing OrElse ModCulprits.Count = 0 Then Return Nothing
                Return ModCulprits(0)
            End Get
        End Property

        Public Function Summary() As String
            If Not HasAnswer Then
                Return "未能确定崩溃原因。建议查看完整日志，或把日志发到社区求助。"
            End If
            Dim conf = If(Confidence = Confidence.Certain, "确定", If(Confidence = Confidence.Likely, "很可能", "可能"))
            ' Naming the mod in the headline is the whole point: "模组冲突" alone
            ' leaves the user where they started.
            Dim modLine = ""
            If LikelyMod IsNot Nothing Then
                modLine = Environment.NewLine & "指向的模组：" & LikelyMod.ToString()
                If LikelyMod.Evidence.Count > 0 Then
                    modLine &= Environment.NewLine & "  依据：" & LikelyMod.Evidence(0)
                End If
            End If
            Return "【" & Title & "】（" & conf & "）" & modLine & Environment.NewLine & Advice
        End Function

    End Class

    ''' <summary>
    ''' Three-tier crash analysis:
    '''   1. Known signatures  - exact, curated patterns; result is Certain.
    '''   2. Heuristic keywords - looser patterns for common failure families; Likely.
    '''   3. Fallback heuristics - exit code, tail inspection; Guess.
    ''' Tier 1 wins; later tiers only fill in when earlier ones find nothing.
    ''' </summary>
    Public Class CrashAnalyzer

        Private ReadOnly _rules As New List(Of CrashRule)

        Public Sub New()
            RegisterDefaults()
        End Sub

        ''' <summary>Analyzer preloaded with the built-in rule set.</summary>
        Public Shared Function CreateDefault() As CrashAnalyzer
            Return New CrashAnalyzer()
        End Function

        Public ReadOnly Property Rules As IReadOnlyList(Of CrashRule)
            Get
                Return _rules
            End Get
        End Property

        Public Sub Register(rule As CrashRule)
            If rule Is Nothing Then Throw New ArgumentNullException(NameOf(rule))
            _rules.Add(rule)
        End Sub

        ''' <summary>Analyze a log file. Missing file yields an empty Unknown report.</summary>
        Public Function AnalyzeFile(logPath As String, Optional exitCode As Integer = 0) As CrashReport
            If String.IsNullOrWhiteSpace(logPath) Then Throw New ArgumentException("logPath required", NameOf(logPath))
            If Not File.Exists(logPath) Then
                Return New CrashReport With {.Cause = CrashCause.Unknown, .LogPath = logPath, .ExitCode = exitCode,
                                              .Title = "日志不存在", .Advice = "找不到日志文件：" & logPath}
            End If
            Dim text As String
            Using fs = New FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
                Using sr As New StreamReader(fs, System.Text.Encoding.UTF8, True)
                    text = sr.ReadToEnd()
                End Using
            End Using
            Dim report = AnalyzeText(text, exitCode)
            report.LogPath = logPath
            Return report
        End Function

        ''' <summary>Analyze raw log text.</summary>
        Public Function AnalyzeText(logText As String, Optional exitCode As Integer = 0) As CrashReport
            Dim report As New CrashReport With {.ExitCode = exitCode}
            If String.IsNullOrEmpty(logText) Then
                report.Title = "日志为空"
                report.Advice = "日志文件没有任何内容，游戏可能没能启动。检查 Java 是否可用。"
                Return report
            End If

            Dim lines = logText.Replace(Convert.ToChar(13).ToString() & Convert.ToChar(10).ToString(), Convert.ToChar(10).ToString()).Split(Convert.ToChar(10))
            report.AnalyzedLines = lines.Length

            ' Tiers 1..3 in order: first tier that produces a hit wins.
            For tier As Integer = 1 To 3
                Dim hits = CollectHits(logText, lines, tier)
                If hits.Count = 0 Then Continue For

                ' Highest confidence first, then most-observed cause.
                hits.Sort(Function(a, b)
                              Dim c = b.Confidence.CompareTo(a.Confidence)
                              If c <> 0 Then Return c
                              Return b.Evidence.Count.CompareTo(a.Evidence.Count)
                          End Function)

                Dim best = hits(0)
                report.Cause = best.Rule.Cause
                report.Confidence = best.Rule.Confidence
                report.Title = best.Rule.Title
                report.Advice = best.Rule.Advice
                report.Evidence.AddRange(best.Evidence)

                ' Attribution runs on the same text, but not as another rule:
                ' "which mod" is orthogonal to "what kind of failure", and both
                ' answers are wanted. A missing-dependency crash benefits from
                ' knowing both that dependencies are missing AND that create
                ' asked for flywheel.
                report.ModCulprits = New ModAttributor().Attribute(logText, ModsDirectory).Culprits
                Return report
            Next

            ' Tier 3 fallback: no rule matched, still say something useful.
            Dim fallback = FallbackGuess(report, lines, logText)
            fallback.ModCulprits = New ModAttributor().Attribute(logText, ModsDirectory).Culprits
            Return fallback
        End Function

        ''' <summary>
        ''' Mods folder consulted when naming a culprit. Empty means only the log
        ''' is used, which still yields ids but no display names.
        ''' </summary>
        Public Property ModsDirectory As String = ""

        Private Class RuleHit
            Public Property Rule As CrashRule
            Public Property Evidence As New List(Of CrashEvidence)
            Public ReadOnly Property Confidence As Confidence
                Get
                    Return Rule.Confidence
                End Get
            End Property
        End Class

        Private Function CollectHits(logText As String, lines As String(), tier As Integer) As List(Of RuleHit)
            Dim byCause As New Dictionary(Of CrashCause, RuleHit)

            For Each rule In _rules
                If rule.Tier <> tier Then Continue For
                If Not rule.RequiresOk(logText) Then Continue For

                For i = 0 To lines.Length - 1
                    Dim line = lines(i)
                    If line.Length = 0 Then Continue For
                    Dim m = rule.Regex.Match(line)
                    If Not m.Success Then Continue For

                    Dim hit As RuleHit = Nothing
                    If Not byCause.TryGetValue(rule.Cause, hit) Then
                        hit = New RuleHit With {.Rule = rule}
                        byCause(rule.Cause) = hit
                    End If
                    hit.Evidence.Add(New CrashEvidence With {.Tier = tier, .Pattern = rule.Pattern,
                                                             .MatchedText = Clip(m.Value, 300), .LineNumber = i + 1})
                    Exit For
                Next
            Next

            Dim result As New List(Of RuleHit)
            For Each pair In byCause
                result.Add(pair.Value)
            Next
            Return result
        End Function

        Private Shared Function Clip(value As String, maxLen As Integer) As String
            If value Is Nothing Then Return ""
            Dim one = value.Replace(Convert.ToChar(13), " "c).Replace(Convert.ToChar(10), " "c).Trim()
            If one.Length <= maxLen Then Return one
            Return one.Substring(0, maxLen) & "..."
        End Function

        Private Function FallbackGuess(report As CrashReport, lines As String(), logText As String) As CrashReport
            report.Cause = CrashCause.Unknown
            report.Confidence = Confidence.Guess

            ' Exit code 1 from the JVM usually means an uncaught exception at boot.
            If report.ExitCode <> 0 Then
                report.Title = "游戏异常退出（退出码 " & report.ExitCode & "）"
                report.Advice = "日志中没有匹配到已知错误。请检查 Java 版本与游戏版本是否匹配，" &
                                "并尝试删除最近安装的模组后重试。"
            Else
                report.Title = "未发现明确错误"
                report.Advice = "日志中没有任何已知崩溃特征。如果游戏确实闪退，请提供完整日志文件。"
            End If

            ' Attach the last exception-looking line as weak evidence.
            For i = lines.Length - 1 To Math.Max(0, lines.Length - 40) Step -1
                Dim line = lines(i)
                If line Is Nothing Then Continue For
                If line.IndexOf("Exception", StringComparison.OrdinalIgnoreCase) >= 0 OrElse
                   line.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0 Then
                    report.Evidence.Add(New CrashEvidence With {.Tier = 3, .Pattern = "尾部异常行",
                                                               .MatchedText = Clip(line, 300), .LineNumber = i + 1})
                    Exit For
                End If
            Next

            Return report
        End Function

        ''' <summary>
        ''' Curated signature list. Tier 1 entries are the ones worth naming
        ''' precisely; tier 2 covers families where wording varies.
        ''' </summary>
        Private Sub RegisterDefaults()

            ' ---- Tier 1: exact, well-known signatures ----
            Register(New CrashRule With {
                .Cause = CrashCause.JavaVersion, .Tier = 1, .Confidence = Confidence.Certain,
                .Pattern = "UnsupportedClassVersionError|class file version \d+\.\d+",
                .Title = "Java 版本不匹配",
                .Advice = "游戏需要的 Java 版本比当前使用的新（或旧）。在启动器里为该版本单独指定正确的 Java：" &
                          "1.17+ 用 Java 17，1.20.5+ 用 Java 21，更老的版本用 Java 8。"})

            Register(New CrashRule With {
                .Cause = CrashCause.JavaMissing, .Tier = 1, .Confidence = Confidence.Certain,
                .Pattern = "Could not find or load main class|no java virtual machine|JAVA_HOME is not set",
                .Title = "找不到 Java 运行环境",
                .Advice = "启动器没有找到可用的 Java。请安装对应版本的 JDK，并在设置里手动指定 java.exe 路径。"})

            Register(New CrashRule With {
                .Cause = CrashCause.OutOfMemory, .Tier = 1, .Confidence = Confidence.Certain,
                .Pattern = "java\.lang\.OutOfMemoryError",
                .Title = "内存不足",
                .Advice = "给游戏分配的内存太小或模组太多。在版本设置里把内存提高到 4096 MB 以上，" &
                          "大型整合包建议 6144-8192 MB，同时关闭其他占内存的程序。"})

            Register(New CrashRule With {
                .Cause = CrashCause.ModMissingDependency, .Tier = 1, .Confidence = Confidence.Certain,
                .Pattern = "Missing or unsupported mandatory dependencies|Mod Resolution failed|" &
                           "requires .* which is missing|Missing dependency",
                .Title = "模组缺少前置",
                .Advice = "有模组缺少依赖。查看日志里列出的 modid，安装对应的前置模组（常见如 Fabric API、" &
                          "Architectury API、GeckoLib），并确认版本与游戏版本一致。"})

            Register(New CrashRule With {
                .Cause = CrashCause.DuplicateMod, .Tier = 1, .Confidence = Confidence.Certain,
                .Pattern = "Duplicate mods found|Found duplicate mod|duplicate modid",
                .Title = "同一个模组装了多份",
                .Advice = "mods 文件夹里有重复的模组（同名不同版本）。删除旧版本，只保留一个。"})

            Register(New CrashRule With {
                .Cause = CrashCause.WrongModLoader, .Tier = 1, .Confidence = Confidence.Likely,
                .Pattern = "This mod is for (Forge|Fabric|NeoForge|Quilt)|requires (forge|fabricloader|neoforge)",
                .Title = "模组与加载器不匹配",
                .Advice = "安装了属于另一种加载器的模组。Forge 版本只能装 Forge 模组，Fabric 版本只能装 Fabric 模组，" &
                          "检查 mods 目录里是否混入了异类。"})

            Register(New CrashRule With {
                .Cause = CrashCause.CorruptJar, .Tier = 1, .Confidence = Confidence.Likely,
                .Pattern = "zip END header not found|invalid LOC header|ZipException|Invalid or corrupt jarfile",
                .Title = "文件损坏",
                .Advice = "有 jar 文件下载不完整或已损坏。删除日志里提到的那个文件，让启动器重新下载。"})

            Register(New CrashRule With {
                .Cause = CrashCause.OpenGlNotSupported, .Tier = 1, .Confidence = Confidence.Certain,
                .Pattern = "OpenGL .*not supported|Pixel format not accelerated|" &
                           "Failed to create (window|context)|GLFW error 65542",
                .Title = "显卡驱动不支持 OpenGL",
                .Advice = "显卡驱动太旧或不支持游戏要求的 OpenGL 版本。更新显卡驱动（NVIDIA/AMD/Intel 官网），" &
                          "笔记本请确认游戏使用独立显卡运行。"})

            Register(New CrashRule With {
                .Cause = CrashCause.AccessViolation, .Tier = 1, .Confidence = Confidence.Likely,
                .Pattern = "EXCEPTION_ACCESS_VIOLATION|SIGSEGV|A fatal error has been detected by the Java Runtime",
                .Title = "Java 崩溃（访问违例）",
                .Advice = "JVM 层面崩溃，通常由显卡驱动、模组里的原生库或内存问题引起。先更新显卡驱动；" &
                          "如果装了含原生库的模组（如光影、优化模组），逐个移除以定位。日志中的 hs_err 文件有更详细信息。"})

            ' ---- Tier 2: looser families ----
            Register(New CrashRule With {
                .Cause = CrashCause.ModConflict, .Tier = 2, .Confidence = Confidence.Likely,
                .Pattern = "Mixin (apply|transformer).*(failed|error)|MixinApplyError|" &
                           "java\.lang\.NoSuchMethodError|java\.lang\.NoSuchFieldError|" &
                           "java\.lang\.ClassNotFoundException",
                .Title = "模组冲突或版本不兼容",
                .Advice = "两个模组互相冲突，或有模组版本与游戏版本不匹配。用二分法排查：先移走一半模组测试，" &
                          "逐步缩小到具体冲突的那一个。"})

            Register(New CrashRule With {
                .Cause = CrashCause.MissingLibrary, .Tier = 2, .Confidence = Confidence.Likely,
                .Pattern = "NoClassDefFoundError|Could not find or load main class net\.(minecraftforge|fabricmc)",
                .Title = "缺少运行库或安装不完整",
                .Advice = "版本文件不完整。在启动器里对该版本执行「修复」或重新安装，让依赖库重新下载。"})

            Register(New CrashRule With {
                .Cause = CrashCause.GraphicsDriver, .Tier = 2, .Confidence = Confidence.Likely,
                .Pattern = "org\.lwjgl\.(opengl|glfw)\.(OpenGLException|GLFWException)|" &
                           "GL_INVALID_(VALUE|OPERATION)|Failed to set video mode",
                .Title = "图形渲染出错",
                .Advice = "显卡驱动或渲染设置有问题。更新显卡驱动；如果开了光影或高级渲染模组，先关掉再试；" &
                          "也可尝试在视频设置里切换渲染器。"})

            Register(New CrashRule With {
                .Cause = CrashCause.ForgeFailed, .Tier = 2, .Confidence = Confidence.Likely,
                .Pattern = "Failed to (load|launch) forge|forge.*failed to start|" &
                           "There was a severe problem during mod loading",
                .Title = "Forge 加载失败",
                .Advice = "Forge 自身加载失败，通常是某个模组在加载阶段抛异常。日志里往上找第一个 " &
                          "「Caused by」，那里通常就是真正的元凶模组。"})

            Register(New CrashRule With {
                .Cause = CrashCause.ConfigBroken, .Tier = 2, .Confidence = Confidence.Likely,
                .Pattern = "com\.google\.gson\.JsonSyntaxException|" &
                           "MalformedJsonException|Invalid config|Config.*(parse|read).*failed",
                .Title = "配置文件损坏",
                .Advice = "某个模组的配置文件写坏了。删除 config 文件夹里最近改动过的文件（或整个 config 目录让游戏重建），" &
                          "再启动一次。"})

            ' ---- Tier 3: weak signals ----
            Register(New CrashRule With {
                .Cause = CrashCause.OutOfMemory, .Tier = 3, .Confidence = Confidence.Guess,
                .Pattern = "GC overhead limit exceeded|Java heap space|unable to create new native thread",
                .Title = "内存压力过大",
                .Advice = "内存分配偏高或系统内存不足。降低分配值、关闭后台程序，或减少同时加载的模组数量。"})

            Register(New CrashRule With {
                .Cause = CrashCause.ModConflict, .Tier = 3, .Confidence = Confidence.Guess,
                .Pattern = "Caused by: java\.lang\.",
                .Title = "模组抛出异常",
                .Advice = "有模组在运行中抛出异常。日志里「Caused by」后面的类名通常能指出是哪个模组，" &
                          "据此移除或更新该模组。"})

        End Sub

    End Class

End Namespace
