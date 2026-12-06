Imports System
Imports System.Collections.Generic
Imports System.Text
Imports System.Threading
Imports Lodestone.Accounts
Imports Lodestone.Core

''' <summary>
''' Offline tests for the authlib-injector response parser and the profile
''' binding rules. The live LittleSkin calls are a separate probe, because a test
''' suite must not depend on a third-party site being up.
''' </summary>
Module VerifyAuthlib

    Private _pass As Integer = 0
    Private _fail As Integer = 0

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
        Console.WriteLine("=== authlib-injector 响应解析验证 ===")
        Console.WriteLine()

        TestSingleProfile()
        TestMultiProfile()
        TestPickByName()
        TestBadName()
        TestNoProfiles()
        TestErrorBody()
        TestServerNormalization()
        TestInjectorArgument()

        Console.WriteLine()
        Console.WriteLine("=== RESULT: " & _pass & " passed, " & _fail & " failed ===")
        Environment.ExitCode = If(_fail = 0, 0, 1)
    End Sub

    ''' <summary>
    ''' Reaches the private parser through Login? No — the parser is fed by HTTP.
    ''' These tests therefore exercise the same JSON shapes through the public
    ''' shape-checking entry: ParseForTest exposes it without a network call.
    ''' </summary>
    Sub TestSingleProfile()
        Console.WriteLine("[1] 单角色账号（selectedProfile 存在）")
        Dim r = AuthlibAuth.ParseAuthBody(
            "{""accessToken"":""tok1"",""clientToken"":""c1""," &
            """selectedProfile"":{""id"":""aaa"",""name"":""Steve""}," &
            """availableProfiles"":[{""id"":""aaa"",""name"":""Steve""}]}", "c1")

        Check("成功", r.Success, r.ErrorMessage)
        Check("角色名", r.UserName = "Steve", r.UserName)
        Check("UUID", r.Uuid = "aaa", r.Uuid)
        Check("令牌", r.AccessToken = "tok1")
        Check("角色列表 1 个", r.AvailableProfiles.Count = 1, r.AvailableProfiles.Count.ToString())
    End Sub

    Sub TestMultiProfile()
        Console.WriteLine("[2] 多角色账号（selectedProfile 为 null，LittleSkin 的真实形态）")
        Dim r = AuthlibAuth.ParseAuthBody(
            "{""accessToken"":""tok2"",""clientToken"":""c2"",""selectedProfile"":null," &
            """availableProfiles"":[" &
            "{""id"":""f7d8f5f7671e4ae39ca06b5effa6b34f"",""name"":""PostHu""}," &
            "{""id"":""61d004cecd8a4ac38a96ab5070995663"",""name"":""Other""}]}", "c2")

        ' This is the bug the live LittleSkin login exposed: requiring
        ' selectedProfile made every multi-character account read as an
        ' unrecognised response even though the server returned 200.
        Check("成功（修复前这里失败）", r.Success, r.ErrorMessage)
        Check("自动取第一个角色", r.UserName = "PostHu", r.UserName)
        Check("UUID 正确", r.Uuid = "f7d8f5f7671e4ae39ca06b5effa6b34f", r.Uuid)
        Check("角色列表 2 个", r.AvailableProfiles.Count = 2, r.AvailableProfiles.Count.ToString())
    End Sub

    Sub TestPickByName()
        Console.WriteLine("[3] 指定角色名")
        Dim body = "{""accessToken"":""tok3"",""clientToken"":""c3"",""selectedProfile"":null," &
                   """availableProfiles"":[" &
                   "{""id"":""id-first"",""name"":""First""}," &
                   "{""id"":""id-wanted"",""name"":""Wanted""}]}"

        Dim r = AuthlibAuth.ParseAuthBody(body, "c3", "Wanted")
        Check("成功", r.Success, r.ErrorMessage)
        Check("选中指定角色", r.UserName = "Wanted", r.UserName)
        Check("UUID 是 Wanted 的", r.Uuid = "id-wanted", r.Uuid)

        ' Case-insensitive: skin sites let users type the name in any case.
        Dim r2 = AuthlibAuth.ParseAuthBody(body, "c3", "wanted")
        Check("大小写不敏感", r2.Success AndAlso r2.UserName = "Wanted", r2.UserName)
    End Sub

    Sub TestBadName()
        Console.WriteLine("[4] 指定不存在的角色")
        Dim body = "{""accessToken"":""tok4"",""clientToken"":""c4"",""selectedProfile"":null," &
                   """availableProfiles"":[{""id"":""id-a"",""name"":""Alpha""}]}"
        Dim r = AuthlibAuth.ParseAuthBody(body, "c4", "NoSuchCharacter")

        ' Falling back to another character would log the user in as somebody
        ' else, so this must fail and say what the real choices are.
        Check("拒绝", Not r.Success)
        Check("错误码", r.ErrorCode = "ProfileNotFound", r.ErrorCode)
        Check("错误信息列出可选角色", r.ErrorMessage.Contains("Alpha"), r.ErrorMessage)
    End Sub

    Sub TestNoProfiles()
        Console.WriteLine("[5] 账号没有任何角色")
        Dim r = AuthlibAuth.ParseAuthBody(
            "{""accessToken"":""tok5"",""clientToken"":""c5"",""selectedProfile"":null,""availableProfiles"":[]}", "c5")

        Check("拒绝", Not r.Success)
        Check("提示去创建角色", r.ErrorMessage.Contains("角色"), r.ErrorMessage)
    End Sub

    Sub TestErrorBody()
        Console.WriteLine("[6] 服务器错误响应")
        Dim r = AuthlibAuth.ParseAuthBody(
            "{""error"":""ForbiddenOperationException"",""errorMessage"":""Invalid credentials. Invalid username or password.""}", "c6")
        Check("拒绝", Not r.Success)
        Check("错误码透传", r.ErrorCode = "ForbiddenOperationException", r.ErrorCode)
        Check("错误信息透传", r.ErrorMessage.Contains("Invalid credentials"), r.ErrorMessage)
    End Sub

    Sub TestServerNormalization()
        Console.WriteLine("[7] 服务器地址规范化")
        Check("补 https", AuthlibAuth.NormalizeServer("littleskin.cn") = "https://littleskin.cn",
              AuthlibAuth.NormalizeServer("littleskin.cn"))
        Check("去尾斜杠", AuthlibAuth.NormalizeServer("https://littleskin.cn/") = "https://littleskin.cn",
              AuthlibAuth.NormalizeServer("https://littleskin.cn/"))
        Check("保留路径", AuthlibAuth.NormalizeServer("https://example.com/api/yggdrasil") = "https://example.com/api/yggdrasil",
              AuthlibAuth.NormalizeServer("https://example.com/api/yggdrasil"))
        Check("空值", AuthlibAuth.NormalizeServer("") = "")
    End Sub

''' <summary>
    ''' The -javaagent argument must NOT carry quotes of its own. The command
    ''' builder quotes an argument when it contains a space and escapes any quote
    ''' inside; a pre-quoted value produced
    '''   "-javaagent:\"C:\...\jar\"=https://site"
    ''' which Java hands to the agent loader with literal backslash-quote
    ''' characters, so the VM died with
    '''   Error opening zip file or JAR manifest missing
    '''   agent library failed to init: instrument
    ''' and nothing launched. This test exists because the symptom appears only
    ''' once a real game starts, not in any unit call.
    ''' </summary>
    Sub TestInjectorArgument()
        Console.WriteLine("[8] 注入器参数格式")

        Dim provider As New AuthlibAccountProvider("https://littleskin.cn")
        Dim arg = provider.GetInjectorArgument("C:\game\runtime\authlib-injector.jar")

        Check("非空", arg <> "", arg)
        Check("以 -javaagent: 开头", arg.StartsWith("-javaagent:"), arg)
        Check("含 jar 路径", arg.Contains("authlib-injector.jar"))
        Check("含服务器地址", arg.Contains("https://littleskin.cn"))
        ' The decisive assertion: no quote characters anywhere in the value.
        ' Built via Convert.ToChar because VB has no backslash escape; writing
        ' "\"" here would end the literal early.
        Dim quoteChar = Convert.ToChar(34)
        Check("不含引号（引号由命令构建器负责）", arg.IndexOf(quoteChar) < 0, arg)
        Check("不含转义引号序列", arg.IndexOf(Convert.ToChar(92) & quoteChar) < 0, arg)

        ' No server means no argument at all, not a half-built one.
        Dim blank As New AuthlibAccountProvider("")
        Check("空服务器返回空串", blank.GetInjectorArgument("x.jar") = "",
              blank.GetInjectorArgument("x.jar"))
        Check("空路径返回空串", provider.GetInjectorArgument("") = "")
    End Sub

End Module
