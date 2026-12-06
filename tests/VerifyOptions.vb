Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Text
Imports Lodestone.Launching

''' <summary>
''' options.txt rewriting. The cases that matter are the ones Minecraft punishes:
''' a dropped key is reset to its default on the next save, and a truncated file
''' is discarded entirely.
''' </summary>
Module VerifyOptions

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
                             "options_" & Guid.NewGuid().ToString("N").Substring(0, 6))
        Directory.CreateDirectory(_root)

        Console.WriteLine("=== 启动设置（options.txt）验证 ===")
        Console.WriteLine("root: " & _root)
        Console.WriteLine()

        Try
            TestFirstRun()
            TestPreserveExisting()
            TestLanguageNotForced()
            TestAccessibilityOff()
            TestIdempotent()
            TestNoPrefs()
            TestCorruptLines()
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

    Private Function NewPath(name As String) As String
        Return Path.Combine(_root, name, "options.txt")
    End Function

    Private Function MakePath(name As String) As String
        Dim p = NewPath(name)
        Directory.CreateDirectory(Path.GetDirectoryName(p))
        Return p
    End Function

    ''' <summary>Reads the file back into a dictionary for assertions.</summary>
    Private Function ReadOptions(path As String) As Dictionary(Of String, String)
        Dim d As New Dictionary(Of String, String)(StringComparer.Ordinal)
        For Each line In File.ReadAllLines(path, Encoding.UTF8)
            Dim t = line.Trim()
            If t.Length = 0 Then Continue For
            Dim sep = t.IndexOf(":"c)
            If sep <= 0 Then Continue For
            d(t.Substring(0, sep)) = t.Substring(sep + 1)
        Next
        Return d
    End Function

    ' ---------------------------------------------------------------

    Sub TestFirstRun()
        Console.WriteLine("[1] 首次运行：文件不存在")

        Dim path = MakePath("first")
        Check("文件初始不存在", Not File.Exists(path))

        Dim prefs As New GameOptionPreferences With {.Language = "zh_cn", .AccessibilityOff = True}
        Dim rep = New GameOptions().Apply(path, prefs)

        Check("成功", rep.Success, rep.Message)
        Check("标记为新建", rep.Created)
        Check("文件已生成", File.Exists(path))
        Check("写入了若干项", rep.KeysWritten > 0, rep.KeysWritten.ToString())

        Dim opts = ReadOptions(path)
        Check("语言为 zh_cn", opts.ContainsKey("lang") AndAlso opts("lang") = "zh_cn",
              If(opts.ContainsKey("lang"), opts("lang"), "<缺失>"))
        Check("含 version 字段", opts.ContainsKey("version"),
              If(opts.ContainsKey("version"), opts("version"), "<缺失>"))
        Check("自动跳跃已关", opts("autoJump") = "false", opts("autoJump"))
        Check("复述已关", opts("narrator") = "0", opts("narrator"))
    End Sub

    Sub TestPreserveExisting()
        Console.WriteLine("[2] 保留既有设置与未知键")

        Dim path = MakePath("preserve")
        File.WriteAllText(path,
            "version:3465" & Convert.ToChar(10) &
            "mouseSensitivity:0.5" & Convert.ToChar(10) &
            "fov:0.0" & Convert.ToChar(10) &
            "someModSetting:42" & Convert.ToChar(10) &
            "lang:en_us" & Convert.ToChar(10), New UTF8Encoding(False))

        Dim prefs As New GameOptionPreferences With {.Language = "zh_cn", .AccessibilityOff = True}
        Dim rep = New Launching.GameOptions().Apply(path, prefs)
        Check("成功", rep.Success, rep.Message)
        Check("不是新建", Not rep.Created)

        Dim opts = ReadOptions(path)
        Check("未知键被保留", opts.ContainsKey("someModSetting") AndAlso opts("someModSetting") = "42",
              If(opts.ContainsKey("someModSetting"), opts("someModSetting"), "<丢失>"))
        Check("鼠标灵敏度未被改动", opts("mouseSensitivity") = "0.5", opts("mouseSensitivity"))
        Check("FOV 未被改动", opts("fov") = "0.0", opts("fov"))
        Check("语言被改为 zh_cn", opts("lang") = "zh_cn", opts("lang"))
    End Sub

    Sub TestLanguageNotForced()
        Console.WriteLine("[3] 不强制语言时保留玩家选择")

        Dim path = MakePath("noForce")
        File.WriteAllText(path, "lang:ja_jp" & Convert.ToChar(10), New UTF8Encoding(False))

        Dim prefs As New GameOptionPreferences With {
            .Language = "zh_cn", .ForceLanguage = False, .AccessibilityOff = False
        }
        Dim rep = New Launching.GameOptions().Apply(path, prefs)
        Check("成功", rep.Success, rep.Message)

        Dim opts = ReadOptions(path)
        Check("玩家的 ja_jp 被保留", opts("lang") = "ja_jp", opts("lang"))
    End Sub

    Sub TestAccessibilityOff()
        Console.WriteLine("[4] 辅助功能全部关闭")

        Dim path = MakePath("access")
        ' Pre-seed the opposite values, as a user who turned them on would have.
        File.WriteAllText(path,
            "version:3465" & Convert.ToChar(10) &
            "autoJump:true" & Convert.ToChar(10) &
            "narrator:2" & Convert.ToChar(10) &
            "showSubtitles:true" & Convert.ToChar(10) &
            "highContrast:true" & Convert.ToChar(10) &
            "viewBobbing:true" & Convert.ToChar(10), New UTF8Encoding(False))

        Dim prefs As New GameOptionPreferences With {.Language = "", .AccessibilityOff = True}
        Dim rep = New Launching.GameOptions().Apply(path, prefs)
        Check("成功", rep.Success, rep.Message)
        Check("改动了若干项", rep.KeysWritten >= 5, rep.KeysWritten.ToString())

        Dim opts = ReadOptions(path)
        Check("autoJump=false", opts("autoJump") = "false", opts("autoJump"))
        Check("narrator=0", opts("narrator") = "0", opts("narrator"))
        Check("showSubtitles=false", opts("showSubtitles") = "false", opts("showSubtitles"))
        Check("highContrast=false", opts("highContrast") = "false", opts("highContrast"))
        Check("viewBobbing=false", opts("viewBobbing") = "false", opts("viewBobbing"))
        Check("补上了未出现的项（fovEffectScale）", opts.ContainsKey("fovEffectScale"),
              If(opts.ContainsKey("fovEffectScale"), opts("fovEffectScale"), "<缺失>"))

        ' First-run screens. onboardAccessibility gates the "enable the Narrator
        ' or visit accessibility settings?" dialog: false suppresses it. Verified
        ' against a real 26.1.2 NeoForge launch, where the dialog appeared with
        ' true and was skipped with false.
        Check("关闭引导屏 onboardAccessibility=false",
              opts.ContainsKey("onboardAccessibility") AndAlso opts("onboardAccessibility") = "false",
              If(opts.ContainsKey("onboardAccessibility"), opts("onboardAccessibility"), "<缺失>"))
        Check("跳过多人游戏警告",
              opts.ContainsKey("skipMultiplayerWarning") AndAlso opts("skipMultiplayerWarning") = "true",
              If(opts.ContainsKey("skipMultiplayerWarning"), opts("skipMultiplayerWarning"), "<缺失>"))
        Check("教程不显示 tutorialStep=none",
              opts.ContainsKey("tutorialStep") AndAlso opts("tutorialStep") = "none",
              If(opts.ContainsKey("tutorialStep"), opts("tutorialStep"), "<缺失>"))
        Check("没有动语言", Not opts.ContainsKey("lang") OrElse opts("lang") = "",
              If(opts.ContainsKey("lang"), opts("lang"), "<无>"))
    End Sub

    Sub TestIdempotent()
        Console.WriteLine("[5] 重复调用不再改动")

        Dim path = MakePath("idem")
        Dim prefs As New GameOptionPreferences With {.Language = "zh_cn", .AccessibilityOff = True}
        Dim g As New Launching.GameOptions()
        Dim r1 = g.Apply(path, prefs)
        Dim beforeText = File.ReadAllText(path)
        Dim r2 = g.Apply(path, prefs)
        Dim afterText = File.ReadAllText(path)

        Check("第二次成功", r2.Success, r2.Message)
        Check("第二次零改动", r2.KeysWritten = 0, r2.KeysWritten.ToString())
        Check("文件内容完全一致", beforeText = afterText)
    End Sub

    Sub TestNoPrefs()
        Console.WriteLine("[6] 未配置时不动文件")

        Dim path = MakePath("noprefs")
        File.WriteAllText(path, "lang:en_us" & Convert.ToChar(10), New UTF8Encoding(False))
        Dim rep = New Launching.GameOptions().Apply(path, Nothing)
        Check("报告未配置", rep.Message.Contains("未配置"), rep.Message)
        Check("文件未被改动", File.ReadAllText(path).Contains("en_us"))
    End Sub

    Sub TestCorruptLines()
        Console.WriteLine("[7] 异常行不导致失败")

        Dim path = MakePath("corrupt")
        ' A line with no colon, a blank line and a duplicate key.
        File.WriteAllText(path,
            "version:3465" & Convert.ToChar(10) &
            Convert.ToChar(10) &
            "no-colon-line" & Convert.ToChar(10) &
            "lang:en_us" & Convert.ToChar(10) &
            "lang:de_de" & Convert.ToChar(10), New UTF8Encoding(False))

        Dim prefs As New GameOptionPreferences With {.Language = "zh_cn", .AccessibilityOff = False}
        Dim rep = New Launching.GameOptions().Apply(path, prefs)
        Check("成功", rep.Success, rep.Message)

        Dim text = File.ReadAllText(path)
        Check("异常行被保留", text.Contains("no-colon-line"))
        Check("语言已更新", ReadOptions(path)("lang") = "zh_cn", ReadOptions(path)("lang"))
        ' A duplicate key must collapse to one line, or Minecraft sees two languages.
        Dim langCount = 0
        For Each line In File.ReadAllLines(path)
            If line.StartsWith("lang:") Then langCount += 1
        Next
        Check("重复键合并为一条", langCount = 1, langCount.ToString())
    End Sub

End Module
