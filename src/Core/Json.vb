Imports System
Imports System.Collections.Generic
Imports System.Globalization
Imports System.Text

Namespace Core

    ''' <summary>
    ''' Minimal JSON reader. The project references only System, System.Core and
    ''' System.Xml, so neither System.Web.Extensions nor Newtonsoft is available.
    ''' Values map to: Dictionary(Of String,Object), List(Of Object), String,
    ''' Double, Boolean, or Nothing.
    ''' </summary>
    Public NotInheritable Class Json

        Private ReadOnly _text As String
        Private _pos As Integer

        Private Sub New(text As String)
            _text = text
            _pos = 0
        End Sub

        Public Shared Function Parse(text As String) As Object
            If text Is Nothing Then Throw New ArgumentNullException(NameOf(text))
            Dim p As New Json(text)
            p.SkipWhitespace()
            Dim value = p.ReadValue()
            p.SkipWhitespace()
            If p._pos < p._text.Length Then
                Throw p.Fail("值之后还有多余内容")
            End If
            Return value
        End Function

        ''' <summary>Parse and require a top-level object.</summary>
        Public Shared Function ParseObject(text As String) As Dictionary(Of String, Object)
            Dim v = Parse(text)
            Dim d = TryCast(v, Dictionary(Of String, Object))
            If d Is Nothing Then Throw New FormatException("JSON 顶层不是对象")
            Return d
        End Function

        Private Function Fail(reason As String) As FormatException
            Return New FormatException("JSON 解析失败（位置 " & _pos & "）：" & reason)
        End Function

        Private Sub SkipWhitespace()
            While _pos < _text.Length
                Dim c = _text(_pos)
                If c = " "c OrElse c = Convert.ToChar(9) OrElse c = Convert.ToChar(10) OrElse c = Convert.ToChar(13) Then
                    _pos += 1
                Else
                    Exit While
                End If
            End While
        End Sub

        Private Function ReadValue() As Object
            If _pos >= _text.Length Then Throw Fail("意外结束")
            Dim c = _text(_pos)
            Select Case c
                Case "{"c
                    Return ReadObject()
                Case "["c
                    Return ReadArray()
                Case """"c
                    Return ReadString()
                Case "t"c
                    Expect("true")
                    Return True
                Case "f"c
                    Expect("false")
                    Return False
                Case "n"c
                    Expect("null")
                    Return Nothing
                Case Else
                    Return ReadNumber()
            End Select
        End Function

        Private Sub Expect(literal As String)
            If _pos + literal.Length > _text.Length Then Throw Fail("期望 " & literal)
            If String.CompareOrdinal(_text, _pos, literal, 0, literal.Length) <> 0 Then
                Throw Fail("期望 " & literal)
            End If
            _pos += literal.Length
        End Sub

        Private Function ReadObject() As Dictionary(Of String, Object)
            Dim result As New Dictionary(Of String, Object)(StringComparer.Ordinal)
            _pos += 1
            SkipWhitespace()
            If _pos < _text.Length AndAlso _text(_pos) = "}"c Then
                _pos += 1
                Return result
            End If
            Do
                SkipWhitespace()
                If _pos >= _text.Length OrElse _text(_pos) <> """"c Then Throw Fail("期望键名")
                Dim key = ReadString()
                SkipWhitespace()
                If _pos >= _text.Length OrElse _text(_pos) <> ":"c Then Throw Fail("期望冒号")
                _pos += 1
                SkipWhitespace()
                result(key) = ReadValue()
                SkipWhitespace()
                If _pos >= _text.Length Then Throw Fail("对象未闭合")
                Dim c = _text(_pos)
                If c = ","c Then
                    _pos += 1
                    Continue Do
                ElseIf c = "}"c Then
                    _pos += 1
                    Exit Do
                Else
                    Throw Fail("期望逗号或右花括号")
                End If
            Loop
            Return result
        End Function

        Private Function ReadArray() As List(Of Object)
            Dim result As New List(Of Object)
            _pos += 1
            SkipWhitespace()
            If _pos < _text.Length AndAlso _text(_pos) = "]"c Then
                _pos += 1
                Return result
            End If
            Do
                SkipWhitespace()
                result.Add(ReadValue())
                SkipWhitespace()
                If _pos >= _text.Length Then Throw Fail("数组未闭合")
                Dim c = _text(_pos)
                If c = ","c Then
                    _pos += 1
                    Continue Do
                ElseIf c = "]"c Then
                    _pos += 1
                    Exit Do
                Else
                    Throw Fail("期望逗号或右方括号")
                End If
            Loop
            Return result
        End Function

        Private Function ReadString() As String
            _pos += 1
            Dim sb As New StringBuilder()
            While _pos < _text.Length
                Dim c = _text(_pos)
                If c = """"c Then
                    _pos += 1
                    Return sb.ToString()
                ElseIf c = "\"c Then
                    _pos += 1
                    If _pos >= _text.Length Then Throw Fail("转义未结束")
                    Dim esc = _text(_pos)
                    Select Case esc
                        Case """"c
                            sb.Append(""""c)
                        Case "\"c
                            sb.Append("\"c)
                        Case "/"c
                            sb.Append("/"c)
                        Case "b"c
                            sb.Append(Convert.ToChar(8))
                        Case "f"c
                            sb.Append(Convert.ToChar(12))
                        Case "n"c
                            sb.Append(Convert.ToChar(10))
                        Case "r"c
                            sb.Append(Convert.ToChar(13))
                        Case "t"c
                            sb.Append(Convert.ToChar(9))
                        Case "u"c
                            If _pos + 4 >= _text.Length Then Throw Fail("\\u 需要 4 位十六进制")
                            Dim hex = _text.Substring(_pos + 1, 4)
                            Dim code As Integer
                            If Not Integer.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, code) Then
                                Throw Fail("非法的 \\u 转义：" & hex)
                            End If
                            sb.Append(Convert.ToChar(code))
                            _pos += 4
                        Case Else
                            Throw Fail("未知转义：\" & esc)
                    End Select
                    _pos += 1
                Else
                    sb.Append(c)
                    _pos += 1
                End If
            End While
            Throw Fail("字符串未闭合")
        End Function

        Private Function ReadNumber() As Object
            Dim start = _pos
            If _pos < _text.Length AndAlso (_text(_pos) = "-"c OrElse _text(_pos) = "+"c) Then _pos += 1
            While _pos < _text.Length
                Dim c = _text(_pos)
                If Char.IsDigit(c) OrElse c = "."c OrElse c = "e"c OrElse c = "E"c OrElse c = "-"c OrElse c = "+"c Then
                    _pos += 1
                Else
                    Exit While
                End If
            End While
            Dim raw = _text.Substring(start, _pos - start)
            Dim value As Double
            If Not Double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, value) Then
                Throw Fail("非法数字：" & raw)
            End If
            Return value
        End Function

    End Class

    ''' <summary>
    ''' Typed accessors over parsed JSON. Every getter tolerates a missing path
    ''' and returns a default instead of throwing, because version.json files in
    ''' the wild routinely omit optional sections.
    ''' </summary>
    Public NotInheritable Class JsonAccess

        Private Sub New()
        End Sub

        Public Shared Function Obj(node As Object) As Dictionary(Of String, Object)
            Return TryCast(node, Dictionary(Of String, Object))
        End Function

        Public Shared Function Arr(node As Object) As List(Of Object)
            Return TryCast(node, List(Of Object))
        End Function

        Public Shared Function Str(node As Object, Optional fallback As String = "") As String
            If node Is Nothing Then Return fallback
            Dim s = TryCast(node, String)
            If s IsNot Nothing Then Return s
            Return fallback
        End Function

        Public Shared Function Num(node As Object, Optional fallback As Double = 0) As Double
            If node Is Nothing Then Return fallback
            If TypeOf node Is Double Then Return CDbl(node)
            Dim s = TryCast(node, String)
            If s IsNot Nothing Then
                Dim d As Double
                If Double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, d) Then Return d
            End If
            Return fallback
        End Function

        Public Shared Function Bool(node As Object, Optional fallback As Boolean = False) As Boolean
            If node Is Nothing Then Return fallback
            If TypeOf node Is Boolean Then Return CBool(node)
            Return fallback
        End Function

        ''' <summary>Follow a path of object keys and array indices.</summary>
        Public Shared Function Path(node As Object, ParamArray keys As String()) As Object
            Dim cur = node
            For Each k In keys
                If cur Is Nothing Then Return Nothing
                Dim d = Obj(cur)
                If d Is Nothing Then Return Nothing
                Dim nextNode As Object = Nothing
                If Not d.TryGetValue(k, nextNode) Then Return Nothing
                cur = nextNode
            Next
            Return cur
        End Function

        Public Shared Function StrPath(node As Object, ParamArray keys As String()) As String
            Return Str(Path(node, keys))
        End Function

        Public Shared Function ObjPath(node As Object, ParamArray keys As String()) As Dictionary(Of String, Object)
            Return Obj(Path(node, keys))
        End Function

        Public Shared Function ArrPath(node As Object, ParamArray keys As String()) As List(Of Object)
            Return Arr(Path(node, keys))
        End Function

        Public Shared Function BoolPath(node As Object, ParamArray keys As String()) As Boolean
            Return Bool(Path(node, keys))
        End Function

        ''' <summary>Object key set, or empty when the node is not an object.</summary>
        Public Shared Function Keys(node As Object) As IEnumerable(Of String)
            Dim d = Obj(node)
            If d Is Nothing Then Return New List(Of String)()
            Return d.Keys
        End Function

        ''' <summary>
        ''' Write a parsed tree back out. Round-tripping matters for loader profiles:
        ''' the server's own JSON is edited in place and written to disk unchanged
        ''' apart from the id/inheritsFrom fields.
        ''' </summary>
        Public Shared Function Serialize(value As Object, Optional indented As Boolean = False) As String
            Dim sb As New StringBuilder()
            WriteValue(sb, value, indented, 0)
            Return sb.ToString()
        End Function

        Private Shared Sub WriteValue(sb As StringBuilder, value As Object, indented As Boolean, depth As Integer)
            If value Is Nothing Then
                sb.Append("null")
                Return
            End If

            Dim d = TryCast(value, Dictionary(Of String, Object))
            If d IsNot Nothing Then
                WriteObject(sb, d, indented, depth)
                Return
            End If

            Dim list = TryCast(value, List(Of Object))
            If list IsNot Nothing Then
                WriteArray(sb, list, indented, depth)
                Return
            End If

            If TypeOf value Is String Then
                WriteString(sb, DirectCast(value, String))
                Return
            End If

            If TypeOf value Is Boolean Then
                sb.Append(If(DirectCast(value, Boolean), "true", "false"))
                Return
            End If

            If TypeOf value Is Double OrElse TypeOf value Is Integer OrElse TypeOf value Is Long OrElse TypeOf value Is Single Then
                Dim num = Convert.ToDouble(value, Globalization.CultureInfo.InvariantCulture)
                ' Serialize() already emits a plain form for integral values.
                If num = Math.Floor(num) AndAlso Math.Abs(num) < 1.0E15 Then
                    sb.Append(CLng(num).ToString(Globalization.CultureInfo.InvariantCulture))
                Else
                    sb.Append(num.ToString("R", Globalization.CultureInfo.InvariantCulture))
                End If
                Return
            End If

            ' Anything else (DateTime, etc.) goes out as its invariant string.
            WriteString(sb, Convert.ToString(value, Globalization.CultureInfo.InvariantCulture))
        End Sub

        Private Shared Sub WriteObject(sb As StringBuilder, d As Dictionary(Of String, Object), indented As Boolean, depth As Integer)
            If d.Count = 0 Then
                sb.Append("{}")
                Return
            End If

            sb.Append("{")
            Dim first = True
            For Each kv In d
                If Not first Then sb.Append(",")
                first = False
                If indented Then NewLine(sb, depth + 1)
                WriteString(sb, kv.Key)
                sb.Append(":")
                If indented Then sb.Append(" ")
                WriteValue(sb, kv.Value, indented, depth + 1)
            Next
            If indented Then NewLine(sb, depth)
            sb.Append("}")
        End Sub

        Private Shared Sub WriteArray(sb As StringBuilder, list As List(Of Object), indented As Boolean, depth As Integer)
            If list.Count = 0 Then
                sb.Append("[]")
                Return
            End If

            sb.Append("[")
            For i = 0 To list.Count - 1
                If i > 0 Then sb.Append(",")
                If indented Then NewLine(sb, depth + 1)
                WriteValue(sb, list(i), indented, depth + 1)
            Next
            If indented Then NewLine(sb, depth)
            sb.Append("]")
        End Sub

        Private Shared Sub NewLine(sb As StringBuilder, depth As Integer)
            sb.Append(Convert.ToChar(10))
            sb.Append(New String(" "c, depth * 2))
        End Sub

        Private Shared Sub WriteString(sb As StringBuilder, value As String)
            sb.Append(Convert.ToChar(34))
            If value IsNot Nothing Then
                For Each ch In value
                    Select Case ch
                        Case """"c
                            sb.Append("\" & Convert.ToChar(34))
                        Case "\"c
                            sb.Append("\\")
                        Case Convert.ToChar(10)
                            sb.Append("\n")
                        Case Convert.ToChar(13)
                            sb.Append("\r")
                        Case Convert.ToChar(9)
                            sb.Append("\t")
                        Case Else
                            If Convert.ToInt32(ch) < 32 Then
                                sb.Append("\u" & Convert.ToInt32(ch).ToString("x4"))
                            Else
                                sb.Append(ch)
                            End If
                    End Select
                Next
            End If
            sb.Append(Convert.ToChar(34))
        End Sub

    End Class

End Namespace
