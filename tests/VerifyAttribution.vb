Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.IO.Compression
Imports System.Text
Imports Lodestone.Crash

''' <summary>
''' Mod attribution: given a crash log, which mod is to blame.
'''
''' The cases are shaped after real loader output. A boolean "did it find
''' something" test would pass on a matcher that blames everything, so the
''' negative cases matter as much as the positive ones.
''' </summary>
Module VerifyAttribution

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
                             "attrib_" & Guid.NewGuid().ToString("N").Substring(0, 6))
        Directory.CreateDirectory(_root)

        Console.WriteLine("=== 崩溃 mod 归因验证 ===")
        Console.WriteLine("root: " & _root)
        Console.WriteLine()

        Try
            TestScanMods()
            TestMissingDependency()
            TestDuplicateMod()
            TestMixinFailure()
            TestStackTracePackage()
            TestSharedPackageRoot()
            TestUnrelatedCrash()
            TestNoModsFolder()
            TestLoaderNotBlamed()
            TestBrokenJar()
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
    ' fixtures: real jars with real metadata
    ' ---------------------------------------------------------------

    ''' <summary>
    ''' Writes a jar with a NeoForge mods.toml and a couple of class entries, so
    ''' the scanner has something authentic to read.
    ''' </summary>
    Private Function MakeModJar(name As String, modId As String, displayName As String,
                                ParamArray packages As String()) As String
        Dim jarPath = Path.Combine(_root, "mods", name)
        Directory.CreateDirectory(Path.GetDirectoryName(jarPath))
        Using zip As ZipArchive = ZipFile.Open(jarPath, ZipArchiveMode.Create)
            Dim toml = "modLoader=""javafml""" & Convert.ToChar(10) &
                       "loaderVersion=""[1,)""" & Convert.ToChar(10) &
                       "license=""MIT""" & Convert.ToChar(10) &
                       Convert.ToChar(10) &
                       "[[mods]]" & Convert.ToChar(10) &
                       "modId=""" & modId & """" & Convert.ToChar(10) &
                       "displayName=""" & displayName & """" & Convert.ToChar(10)
            WriteEntry(zip, "META-INF/neoforge.mods.toml", toml)
            For Each pkg In packages
                Dim p = pkg.Replace("."c, "/"c)
                WriteEntry(zip, p & "/SomeClass.class", "not a real class")
                WriteEntry(zip, p & "/other/Another.class", "not a real class")
            Next
        End Using
        Return jarPath
    End Function

    Private Sub WriteEntry(zip As ZipArchive, name As String, text As String)
        Dim e = zip.CreateEntry(name)
        Using s = e.Open()
            Dim b = New UTF8Encoding(False).GetBytes(text)
            s.Write(b, 0, b.Length)
        End Using
    End Sub

    Private Sub ResetMods()
        Dim d = Path.Combine(_root, "mods")
        If Directory.Exists(d) Then Directory.Delete(d, True)
        Directory.CreateDirectory(d)
    End Sub

    ' ---------------------------------------------------------------

    Sub TestScanMods()
        Console.WriteLine("[1] 扫描 mods 目录")
        ResetMods()
        MakeModJar("create-0.5.1.jar", "create", "Create", "com.simibubi.create")
        MakeModJar("jei-15.2.jar", "jei", "Just Enough Items", "mezz.jei")

        Dim mods = ModAttributor.ScanMods(Path.Combine(_root, "mods"))
        Check("扫到两个 mod", mods.Count = 2, mods.Count.ToString())

        Dim create = mods.Find(Function(m) m.ModId = "create")
        Check("读到 modId", create IsNot Nothing)
        Check("读到 displayName", create IsNot Nothing AndAlso create.DisplayName = "Create",
              If(create Is Nothing, "", create.DisplayName))
        Check("读到包前缀", create IsNot Nothing AndAlso
              create.Packages.Contains("com.simibubi.create"),
              If(create Is Nothing, "", String.Join(",", create.Packages.ToArray())))

        Dim jei = mods.Find(Function(m) m.ModId = "jei")
        Check("第二个 mod 也读了", jei IsNot Nothing AndAlso jei.DisplayName = "Just Enough Items",
              If(jei Is Nothing, "", jei.DisplayName))
    End Sub

    Sub TestMissingDependency()
        Console.WriteLine("[2] 缺前置（NeoForge 真实格式）")
        ResetMods()
        MakeModJar("create-0.5.1.jar", "create", "Create", "com.simibubi.create")

        Dim log =
            "net.neoforged.fml.ModLoadingException: Mod Resolution failed" & NL() &
            "Missing or unsupported mandatory dependencies:" & NL() &
            "	Mod ID: 'flywheel', Requested by: 'create', Actual version: '[MISSING]'" & NL() &
            "	Mod ID: 'ponder', Requested by: 'create', Actual version: '[MISSING]'" & NL()

        Dim rep = New ModAttributor().Attribute(log, Path.Combine(_root, "mods"))
        Check("找到元凶", rep.HasCulprit, rep.Message)
        Dim top = rep.Top()
        Check("指向 create", top IsNot Nothing AndAlso top.ModId = "create",
              If(top Is Nothing, "", top.ModId))
        Check("显示可读名", top IsNot Nothing AndAlso top.DisplayName = "Create",
              If(top Is Nothing, "", top.DisplayName))
        Check("置信度高", top IsNot Nothing AndAlso top.Score >= 70,
              If(top Is Nothing, "", top.Score.ToString()))
        Check("有证据行", top IsNot Nothing AndAlso top.Evidence.Count > 0)
        ' flywheel is named as a MISSING dependency, not as an installed culprit.
        Dim fly = rep.Culprits.Find(Function(c) c.ModId = "flywheel")
        Check("缺失的前置也被列出", fly IsNot Nothing,
              If(fly Is Nothing, "未列出", fly.ModId))
    End Sub

    Sub TestDuplicateMod()
        Console.WriteLine("[3] 重复安装")
        ResetMods()
        MakeModJar("jei-15.2.jar", "jei", "Just Enough Items", "mezz.jei")

        Dim log = "java.lang.RuntimeException: Duplicate mods found" & NL() &
                  "Found duplicate mod jei, files: jei-15.2.jar, jei-15.0.jar" & NL()

        Dim rep = New ModAttributor().Attribute(log, Path.Combine(_root, "mods"))
        Dim top = rep.Top()
        Check("找到元凶", rep.HasCulprit, rep.Message)
        Check("指向 jei", top IsNot Nothing AndAlso top.ModId = "jei",
              If(top Is Nothing, "", top.ModId))
        Check("置信度很高", top IsNot Nothing AndAlso top.Score >= 80,
              If(top Is Nothing, "", top.Score.ToString()))
    End Sub

    Sub TestMixinFailure()
        Console.WriteLine("[4] Mixin 失败")
        ResetMods()
        MakeModJar("sodium-0.6.jar", "sodium", "Sodium", "net.caffeinemc.sodium")

        Dim log = "org.spongepowered.asm.mixin.injection.throwables.InvalidInjectionException: " & NL() &
                  "Mixin apply failed for sodium.mixins.json:MixinChunkRenderer" & NL() &
                  "at org.spongepowered.asm.mixin..." & NL()

        Dim rep = New ModAttributor().Attribute(log, Path.Combine(_root, "mods"))
        Dim top = rep.Top()
        Check("找到元凶", rep.HasCulprit, rep.Message)
        Check("指向 sodium", top IsNot Nothing AndAlso top.ModId = "sodium",
              If(top Is Nothing, "", top.ModId))
    End Sub

    Sub TestStackTracePackage()
        Console.WriteLine("[5] 堆栈里的包名（无显式 modid）")
        ResetMods()
        MakeModJar("create-0.5.1.jar", "create", "Create", "com.simibubi.create")

        Dim log = "java.lang.NoSuchMethodError: com.simibubi.create.foundation.block.SomeBlock.tick()V" & NL() &
                  "	at com.simibubi.create.foundation.block.SomeBlock.tick(SomeBlock.java:120)" & NL() &
                  "Caused by: java.lang.NoClassDefFoundError: com/simibubi/create/SomeClass" & NL()

        Dim rep = New ModAttributor().Attribute(log, Path.Combine(_root, "mods"))
        Dim top = rep.Top()
        Check("找到元凶", rep.HasCulprit, rep.Message)
        Check("指向 create", top IsNot Nothing AndAlso top.ModId = "create",
              If(top Is Nothing, "", top.ModId))
    End Sub

    ''' <summary>
    ''' Two mods sharing a package root must not both be blamed.
    '''
    ''' Sodium and Sodium Extra both ship classes under net.caffeinemc.mods, so
    ''' matching the shared prefix nominated whichever was scanned first as a
    ''' second culprit with the same stack evidence. The real pack reproduced it:
    ''' a Sodium Extra mixin failure also named Sodium.
    ''' </summary>
    Sub TestSharedPackageRoot()
        Console.WriteLine("[5b] 两个 mod 共用包根（不应互相牵连）")
        ResetMods()
        MakeModJar("sodium-0.9.2.jar", "sodium", "Sodium", "net.caffeinemc.mods.sodium")
        MakeModJar("sodium-extra-0.9.5.jar", "sodium-extra", "Sodium Extra",
                   "net.caffeinemc.mods.sodiumextra")

        Dim log = "Caused by: org.spongepowered.asm.mixin.throwables.MixinApplyError: " &
                  "Mixin [sodium-extra.mixins.json:MixinOptionsScreen] from mod [sodium-extra] failed" & NL() &
                  "	at net.caffeinemc.mods.sodiumextra.SodiumExtra.onInitializeClient(SodiumExtra.java:142)" & NL()

        Dim rep = New ModAttributor().Attribute(log, Path.Combine(_root, "mods"))
        Dim top = rep.Top()
        Check("指向 sodium-extra", top IsNot Nothing AndAlso top.ModId = "sodium-extra",
              If(top Is Nothing, "", top.ModId))
        ' The failure mode that matters: a bystander with identical evidence.
        Check("没有牵连 sodium", rep.Culprits.Count = 1,
              "culprits=" & rep.Culprits.Count)
    End Sub

    Sub TestUnrelatedCrash()
        Console.WriteLine("[6] 与 mod 无关的崩溃（不应乱指）")
        ResetMods()
        MakeModJar("create-0.5.1.jar", "create", "Create", "com.simibubi.create")
        MakeModJar("jei-15.2.jar", "jei", "Just Enough Items", "mezz.jei")

        Dim log = "java.lang.OutOfMemoryError: Java heap space" & NL() &
                  "	at java.util.Arrays.copyOf(Arrays.java:3236)" & NL()

        Dim rep = New ModAttributor().Attribute(log, Path.Combine(_root, "mods"))
        ' Blaming an installed mod for an unrelated heap failure is the failure
        ' mode that makes attribution useless, so this must stay empty.
        Check("没有误判", Not rep.HasCulprit,
              If(rep.HasCulprit, rep.Top().ModId, "无"))
        Check("扫描数量正确", rep.ScannedMods = 2, rep.ScannedMods.ToString())
        Check("给出说明", rep.Message <> "", rep.Message)
    End Sub

    Sub TestNoModsFolder()
        Console.WriteLine("[7] 没有 mods 目录")
        Dim log = "Missing or unsupported mandatory dependencies:" & NL() &
                  "	Mod ID: 'flywheel', Requested by: 'create'" & NL()
        Dim rep = New ModAttributor().Attribute(log, Path.Combine(_root, "nonexistent"))
        Check("仍然能找到（不依赖目录）", rep.HasCulprit, rep.Message)
        Check("扫描数为 0", rep.ScannedMods = 0, rep.ScannedMods.ToString())
    End Sub

    Sub TestLoaderNotBlamed()
        Console.WriteLine("[8] 加载器本身不应被当成 mod")
        ResetMods()
        Dim log = "Mod ID: 'neoforge', Requested by: 'minecraft'" & NL() &
                  "modid: minecraft" & NL() &
                  "modid: mixin" & NL()
        Dim rep = New ModAttributor().Attribute(log, Path.Combine(_root, "mods"))
        Check("没有把 neoforge 当成元凶",
              Not rep.Culprits.Exists(Function(c) c.ModId = "neoforge"),
              If(rep.HasCulprit, rep.Top().ModId, "无"))
        Check("没有把 minecraft 当成元凶",
              Not rep.Culprits.Exists(Function(c) c.ModId = "minecraft"))
    End Sub

    Sub TestBrokenJar()
        Console.WriteLine("[9] 损坏的 jar 不应让扫描崩溃")
        ResetMods()
        File.WriteAllText(Path.Combine(_root, "mods", "broken.jar"), "this is not a zip")
        MakeModJar("good-1.0.jar", "good", "Good Mod", "com.good.mod")

        Dim mods = ModAttributor.ScanMods(Path.Combine(_root, "mods"))
        Check("扫描未抛异常", mods IsNot Nothing)
        Check("好的 jar 仍被读到", mods.Exists(Function(m) m.ModId = "good"),
              mods.Count.ToString())
    End Sub

    Private Function NL() As String
        Return Convert.ToChar(10).ToString()
    End Function

End Module
