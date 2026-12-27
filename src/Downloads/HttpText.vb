Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Net
Imports System.Text
Imports System.Threading

Namespace Downloads

    ''' <summary>
    ''' Process-wide TLS policy for every outbound HTTPS call. .NET Framework
    ''' 4.8 leaves SecurityProtocol at SystemDefault, which on some hosts (group
    ''' policy, hardened images, sandboxed child processes) answers the first
    ''' HTTPS handshake with "未能创建 SSL/TLS 安全通道" even though TLS 1.2/1.3
    ''' work fine when requested explicitly. Pinning 1.2 here (1.3 when the OS
    ''' offers it) costs nothing on healthy machines and unbreaks the rest.
    ''' Idempotent: HttpText, HttpPost and Downloader all call it before use.
    ''' </summary>
    Public Class TlsPolicy

        Private Shared _applied As Boolean = False
        Private Shared ReadOnly _gate As New Object()

        Public Shared Sub Ensure()
            If _applied Then Return
            SyncLock _gate
                If _applied Then Return
                Try
                    Dim supported = [Enum].ToObject(GetType(SecurityProtocolType),
                        CType(3072, Integer) Or CType(12288, Integer)) ' Tls12 | Tls13
                    ServicePointManager.SecurityProtocol = supported
                Catch
                    ' Tls13 unknown on old OS builds; fall back to 1.2 alone.
                    Try
                        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12
                    Catch
                    End Try
                End Try
                ' .NET Framework defaults to 2 connections per host. With 8 worker
                ' threads in Parallel.For that quietly serialised the downloads
                ' back down to 2, so the batch downloader looked concurrent but
                ' was not. Raise the ceiling to match MaxConcurrency (8).
                Try
                    ServicePointManager.DefaultConnectionLimit = 8
                Catch
                End Try
                _applied = True
            End SyncLock
        End Sub

    End Class

    ''' <summary>
    ''' Fetches small text resources (version manifests, loader profiles).
    ''' Tries each address in order and returns the first body that arrives;
    ''' an empty string means every address failed. File downloads stay in
    ''' Downloader — this is only for metadata that gets parsed, not stored.
    ''' </summary>
    Public Class HttpText

        ''' <summary>
        ''' Per-request budget for metadata bodies. Mirror hosts answer large
        ''' maven-metadata.xml files slowly (observed ~19s through a redirect),
        ''' so a 20s ceiling turned a working mirror into a silent empty result.
        ''' </summary>
        Public Shared Property TimeoutMs As Integer = 60000
        Public Shared Property UserAgent As String =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Lodestone/1.0"

        ''' <summary>
        ''' Attempts per address. Mirror metadata endpoints drop connections
        ''' intermittently (measured: one timeout in three for the same URL that
        ''' serves in under a second on the next call). Without a retry a single
        ''' dropped connection surfaced as "no builds available", which reads as
        ''' a missing version rather than a transient network fault.
        ''' </summary>
        Public Shared Property AttemptsPerUrl As Integer = 3

        ''' <summary>
        ''' First successful body from the given addresses, or "" when all fail.
        ''' </summary>
        Public Shared Function TryGet(urls As IEnumerable(Of String),
                                      Optional cancellation As CancellationToken = Nothing) As String
            If urls Is Nothing Then Return ""
            For Each url In urls
                If String.IsNullOrWhiteSpace(url) Then Continue For
                For attempt As Integer = 1 To Math.Max(1, AttemptsPerUrl)
                    ' Cancellation is NOT the same as "this host has nothing".
                    ' Before this change, aborting via the token made the request
                    ' throw, TryGetOne swallowed it and returned "", and callers
                    ' reported "没有可用版本" for what was actually a timeout. The
                    ' loader page watchdog cancels at 45s, so a slow host looked
                    ' like a Minecraft version with zero builds.
                    If cancellation.IsCancellationRequested Then Throw New OperationCanceledException(cancellation)
                    Dim body = TryGetOne(url, cancellation)
                    If Not String.IsNullOrEmpty(body) Then Return body
                    If cancellation.IsCancellationRequested Then Throw New OperationCanceledException(cancellation)
                    If attempt < AttemptsPerUrl Then Thread.Sleep(250 * attempt)
                Next
            Next
            Return ""
        End Function

        Public Shared Function TryGet(url As String,
                                      Optional cancellation As CancellationToken = Nothing) As String
            Return TryGet({url}, cancellation)
        End Function

        ''' <summary>
        ''' Single request with extra headers, for APIs that require a key
        ''' (CurseForge sends x-api-key). Returns "" on any failure.
        ''' </summary>
        Public Shared Function TryGetWithHeaders(url As String, headers As IDictionary(Of String, String),
                                                 Optional cancellation As CancellationToken = Nothing) As String
            If String.IsNullOrWhiteSpace(url) Then Return ""
            Return TryGetOne(url, cancellation, headers)
        End Function

        Private Shared Function TryGetOne(url As String, cancellation As CancellationToken,
                                          Optional headers As IDictionary(Of String, String) = Nothing) As String
            TlsPolicy.Ensure()
            Try
                Dim req = DirectCast(WebRequest.Create(url), HttpWebRequest)
                req.Method = "GET"
                req.Timeout = TimeoutMs
                req.ReadWriteTimeout = TimeoutMs
                req.UserAgent = UserAgent
                req.AutomaticDecompression = DecompressionMethods.GZip Or DecompressionMethods.Deflate

                If headers IsNot Nothing Then
                    For Each pair In headers
                        If String.Equals(pair.Key, "User-Agent", StringComparison.OrdinalIgnoreCase) Then
                            req.UserAgent = pair.Value
                        Else
                            req.Headers(pair.Key) = pair.Value
                        End If
                    Next
                End If

                If cancellation.CanBeCanceled Then
                    ' Abort() is the only cancellation hook WebRequest offers;
                    ' registering it is harmless when the request completes first.
                    Dim registration = cancellation.Register(Sub()
                                                                 Try
                                                                     req.Abort()
                                                                 Catch
                                                                 End Try
                                                             End Sub)
                    Try
                        Using resp = DirectCast(req.GetResponse(), HttpWebResponse)
                            Return ReadBody(resp)
                        End Using
                    Finally
                        registration.Dispose()
                    End Try
                Else
                    Using resp = DirectCast(req.GetResponse(), HttpWebResponse)
                        Return ReadBody(resp)
                    End Using
                End If
            Catch
                Return ""
            End Try
        End Function

        Private Shared Function ReadBody(resp As HttpWebResponse) As String
            If resp Is Nothing Then Return ""
            If resp.StatusCode <> HttpStatusCode.OK Then Return ""

            Using stream = resp.GetResponseStream()
                If stream Is Nothing Then Return ""
                Using reader As New StreamReader(stream, Encoding.UTF8)
                    Return reader.ReadToEnd()
                End Using
            End Using
        End Function

    End Class

End Namespace
