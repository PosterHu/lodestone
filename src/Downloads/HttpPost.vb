Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Net
Imports System.Text
Imports System.Threading

Namespace Downloads

    ''' <summary>Outcome of a POST/GET, including the body on error responses.</summary>
    Public Class HttpResult
        Public Property Success As Boolean = False
        Public Property StatusCode As Integer = 0
        Public Property Body As String = ""
        Public Property ErrorMessage As String = ""

        ''' <summary>True when the server answered but with a non-2xx code.</summary>
        Public ReadOnly Property HasResponse As Boolean
            Get
                Return StatusCode > 0
            End Get
        End Property
    End Class

    ''' <summary>
    ''' POST/GET for auth flows. Unlike HttpText this keeps the error body,
    ''' because Microsoft and authlib put the reason there ("must sign in again",
    ''' "ForbiddenOperationException") and the caller must branch on it.
    ''' </summary>
    Public NotInheritable Class HttpPost

        Public Shared Property TimeoutMs As Integer = 30000
        Public Shared Property UserAgent As String =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Lodestone/1.0"

        ''' <summary>application/x-www-form-urlencoded POST.</summary>
        Public Shared Function PostForm(url As String, form As IDictionary(Of String, String),
                                        Optional headers As IDictionary(Of String, String) = Nothing,
                                        Optional cancellation As CancellationToken = Nothing) As HttpResult
            Dim pairs As New List(Of String)
            If form IsNot Nothing Then
                For Each kv In form
                    pairs.Add(Uri.EscapeDataString(kv.Key) & "=" & Uri.EscapeDataString(If(kv.Value, "")))
                Next
            End If
            Return Send(url, "POST", String.Join("&", pairs.ToArray()),
                        "application/x-www-form-urlencoded", headers, cancellation)
        End Function

        ''' <summary>application/json POST.</summary>
        Public Shared Function PostJson(url As String, json As String,
                                        Optional headers As IDictionary(Of String, String) = Nothing,
                                        Optional cancellation As CancellationToken = Nothing) As HttpResult
            Return Send(url, "POST", json, "application/json", headers, cancellation)
        End Function

        ''' <summary>GET with optional bearer/extra headers.</summary>
        Public Shared Function [Get](url As String,
                                     Optional headers As IDictionary(Of String, String) = Nothing,
                                     Optional cancellation As CancellationToken = Nothing) As HttpResult
            Return Send(url, "GET", Nothing, Nothing, headers, cancellation)
        End Function

        Private Shared Function Send(url As String, method As String, body As String,
                                     contentType As String,
                                     headers As IDictionary(Of String, String),
                                     cancellation As CancellationToken) As HttpResult
            TlsPolicy.Ensure()

            Dim result As New HttpResult()
            If String.IsNullOrWhiteSpace(url) Then
                result.ErrorMessage = "URL 为空"
                Return result
            End If

            Dim req As HttpWebRequest = Nothing
            Dim registration As CancellationTokenRegistration = Nothing

            Try
                req = DirectCast(WebRequest.Create(url), HttpWebRequest)
                req.Method = method
                req.Timeout = TimeoutMs
                req.ReadWriteTimeout = TimeoutMs
                req.UserAgent = UserAgent
                req.AllowAutoRedirect = True
                req.AutomaticDecompression = DecompressionMethods.GZip Or DecompressionMethods.Deflate

                If headers IsNot Nothing Then
                    For Each kv In headers
                        If String.Equals(kv.Key, "User-Agent", StringComparison.OrdinalIgnoreCase) Then
                            req.UserAgent = kv.Value
                        ElseIf String.Equals(kv.Key, "Accept", StringComparison.OrdinalIgnoreCase) Then
                            req.Accept = kv.Value
                        Else
                            req.Headers(kv.Key) = kv.Value
                        End If
                    Next
                End If

                If body IsNot Nothing Then
                    req.ContentType = contentType
                    Dim bytes = Encoding.UTF8.GetBytes(body)
                    req.ContentLength = bytes.Length
                    Using s = req.GetRequestStream()
                        s.Write(bytes, 0, bytes.Length)
                    End Using
                End If

                If cancellation.CanBeCanceled Then
                    registration = cancellation.Register(Sub()
                                                             Try
                                                                 req.Abort()
                                                             Catch
                                                             End Try
                                                         End Sub)
                End If

                Using resp = DirectCast(req.GetResponse(), HttpWebResponse)
                    result.StatusCode = CInt(resp.StatusCode)
                    result.Body = ReadStream(resp)
                    result.Success = True
                End Using
            Catch ex As WebException
                ' Error bodies matter here: Microsoft explains failures in them.
                Dim resp = TryCast(ex.Response, HttpWebResponse)
                If resp IsNot Nothing Then
                    Try
                        result.StatusCode = CInt(resp.StatusCode)
                        result.Body = ReadStream(resp)
                        result.ErrorMessage = "HTTP " & result.StatusCode & "：" & Truncate(result.Body, 400)
                    Finally
                        resp.Dispose()
                    End Try
                Else
                    result.ErrorMessage = ex.Message
                End If
                result.Success = False
            Catch ex As Exception
                result.ErrorMessage = ex.Message
                result.Success = False
            Finally
                If registration.Equals(Nothing) = False Then registration.Dispose()
            End Try

            Return result
        End Function

        Private Shared Function ReadStream(resp As HttpWebResponse) As String
            Using s = resp.GetResponseStream()
                If s Is Nothing Then Return ""
                Using reader As New StreamReader(s, Encoding.UTF8)
                    Return reader.ReadToEnd()
                End Using
            End Using
        End Function

        Private Shared Function Truncate(text As String, max As Integer) As String
            If String.IsNullOrEmpty(text) Then Return ""
            If text.Length <= max Then Return text
            Return text.Substring(0, max) & "…"
        End Function

    End Class

End Namespace
