Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Net
Imports System.Security.Cryptography
Imports System.Text
Imports System.Threading
Imports Lodestone.Tasks

Namespace Downloads

    ''' <summary>One file to fetch. Relative paths resolve against the source chain.</summary>
    Public Class DownloadItem

        Public Property Url As String
        Public Property TargetPath As String
        Public Property ExpectedSha1 As String
        Public Property SizeHint As Long = -1
        Public Property SourceChainKey As String = "libraries"
        ''' <summary>When set, the file is skipped if it already exists with this size.</summary>
        Public Property SkipIfExists As Boolean = True

        Public Sub New(url As String, targetPath As String)
            Me.Url = url
            Me.TargetPath = targetPath
        End Sub

        Public ReadOnly Property IsAbsoluteUrl As Boolean
            Get
                Return Url IsNot Nothing AndAlso
                       (Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) OrElse
                        Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            End Get
        End Property

    End Class

    Public Class DownloadResult

        ''' <summary>
        ''' UsedSource value when the file was already present and verified, so
        ''' nothing was transferred. Callers test against this instead of the
        ''' display text, which is allowed to change.
        ''' </summary>
        Public Const SourceExisting As String = "已有文件"

        Public Property Success As Boolean
        Public Property TargetPath As String
        Public Property BytesDownloaded As Long
        Public Property UsedSource As String
        Public Property Attempts As Integer
        Public Property WasResumed As Boolean
        Public Property ErrorMessage As String

        Public Overrides Function ToString() As String
            If Success Then Return "OK " & TargetPath & " (" & BytesDownloaded & " B, " & UsedSource & ")"
            Return "FAIL " & TargetPath & ": " & ErrorMessage
        End Function

    End Class

    ''' <summary>
    ''' Token bucket throttle. Zero rate means unlimited.
    ''' </summary>
    Friend Class SpeedLimiter

        Private ReadOnly _bytesPerSecond As Long
        Private _tokens As Double
        Private _lastTick As Long
        Private ReadOnly _lock As New Object()

        Public Sub New(bytesPerSecond As Long)
            _bytesPerSecond = bytesPerSecond
            _tokens = If(bytesPerSecond > 0, bytesPerSecond, 0)
            _lastTick = Environment.TickCount
        End Sub

        ''' <summary>
        ''' Charge count bytes against the bucket. Sleeps outside the lock so
        ''' concurrent downloads do not serialize on each other's wait.
        ''' </summary>
        Public Sub Consume(count As Integer)
            If _bytesPerSecond <= 0 Then Return

            Dim waitMs As Integer = 0
            SyncLock _lock
                Dim now = Environment.TickCount
                Dim elapsed = Math.Max(0, now - _lastTick) / 1000.0
                _lastTick = now
                _tokens = Math.Min(CDbl(_bytesPerSecond), _tokens + elapsed * _bytesPerSecond)
                _tokens -= count
                If _tokens < 0 Then
                    waitMs = CInt(Math.Ceiling(-_tokens / _bytesPerSecond * 1000.0))
                    ' Treat the awaited time as already elapsed tokens.
                    _tokens = 0
                End If
            End SyncLock

            If waitMs > 0 Then Thread.Sleep(Math.Min(waitMs, 1000))
        End Sub

    End Class

    ''' <summary>
    ''' Downloads files with resume, SHA1 verification, multi-source fallback
    ''' and bounded concurrency, keeping the transport separate from the
    ''' version/loader logic.
    ''' </summary>
    Public Class Downloader

        Private ReadOnly _registry As DownloadSourceRegistry
        Private ReadOnly _limiter As SpeedLimiter

        Public Property MaxConcurrency As Integer = 8
        Public Property MaxRetriesPerSource As Integer = 2
        Public Property AllowResume As Boolean = True
        Public Property TimeoutMs As Integer = 30000

        ''' <summary>The hard ceiling for concurrent file transfers, per the spec.</summary>
        Public Const MaxAllowedConcurrency As Integer = 8

        Private ReadOnly _gate As SemaphoreSlim

        ' Observability for tests: peak number of transfers that were actually
        ' running at the same moment. Not used for control flow.
        Private Shared _activeTransfers As Integer = 0
        Private Shared _peakTransfers As Integer = 0

        ''' <summary>Highest simultaneous transfer count seen in this process.</summary>
        Public Shared ReadOnly Property PeakConcurrentTransfers As Integer
            Get
                Return Threading.Volatile.Read(_peakTransfers)
            End Get
        End Property

        ''' <summary>Resets the peak counter (tests only).</summary>
        Public Shared Sub ResetPeakConcurrency()
            Threading.Interlocked.Exchange(_peakTransfers, 0)
        End Sub

        Public Sub New(Optional registry As DownloadSourceRegistry = Nothing, Optional speedLimitBytesPerSecond As Long = 0)
            _registry = If(registry, DownloadSourceRegistry.CreateDefault())
            _limiter = New SpeedLimiter(speedLimitBytesPerSecond)
            _gate = New SemaphoreSlim(EffectiveConcurrency, EffectiveConcurrency)
        End Sub

        ''' <summary>
        ''' Clamp MaxConcurrency into 1..8. The UI exposes the value as a setting,
        ''' and an unbounded value would let a batch open dozens of sockets at once.
        ''' </summary>
        Private ReadOnly Property EffectiveConcurrency As Integer
            Get
                Dim n = MaxConcurrency
                If n < 1 Then n = 1
                If n > MaxAllowedConcurrency Then n = MaxAllowedConcurrency
                Return n
            End Get
        End Property

        ''' <summary>Marks entry/exit of one transfer for the peak counter.</summary>
        Private Shared Sub EnterTransfer()
            Dim now = Threading.Interlocked.Increment(_activeTransfers)
            Dim observed As Integer
            Do
                observed = Threading.Volatile.Read(_peakTransfers)
                If now <= observed Then Exit Do
            Loop While Threading.Interlocked.CompareExchange(_peakTransfers, now, observed) <> observed
        End Sub

        Private Shared Sub ExitTransfer()
            Threading.Interlocked.Decrement(_activeTransfers)
        End Sub

        Public ReadOnly Property Registry As DownloadSourceRegistry
            Get
                Return _registry
            End Get
        End Property

        ''' <summary>Download one file, trying each source in its chain.</summary>
        Public Function Download(item As DownloadItem, cancellation As CancellationToken,
                                 Optional progress As Action(Of Double, String) = Nothing) As DownloadResult
            TlsPolicy.Ensure()

            Dim result As New DownloadResult With {.TargetPath = item.TargetPath}

            If String.IsNullOrWhiteSpace(item.TargetPath) Then Throw New ArgumentException("TargetPath required", NameOf(item))

            ' Skip when the file is already present and correct. Verifying the
            ' hash (not just the size) is what lets a repeat install finish
            ' without re-fetching every library, and it keeps a flaky mirror
            ' from turning an already-complete install into a reported failure.
            ' Before this checked only the size when no hash was known, and
            ' libraries always carry a hash, so nothing was ever skipped.
            If item.SkipIfExists AndAlso File.Exists(item.TargetPath) Then
                Dim fi As New FileInfo(item.TargetPath)
                Dim sizeMatches = item.SizeHint < 0 OrElse fi.Length = item.SizeHint
                If sizeMatches Then
                    Dim alreadyGood = String.IsNullOrWhiteSpace(item.ExpectedSha1) OrElse
                                      String.Equals(ComputeSha1(item.TargetPath), item.ExpectedSha1.Trim(),
                                                    StringComparison.OrdinalIgnoreCase)
                    If alreadyGood Then
                        result.Success = True
                        result.BytesDownloaded = fi.Length
                        result.UsedSource = DownloadResult.SourceExisting
                        If progress IsNot Nothing Then progress(100, "已存在且校验通过，跳过")
                        Return result
                    End If
                End If
            End If

            Dim dir = System.IO.Path.GetDirectoryName(item.TargetPath)
            If Not String.IsNullOrEmpty(dir) AndAlso Not Directory.Exists(dir) Then Directory.CreateDirectory(dir)

            Dim chain = _registry.TryGetChain(item.SourceChainKey)
            Dim candidates As New List(Of DownloadSource)
            If chain IsNot Nothing Then candidates.AddRange(chain.Sources)

            ' Absolute URLs name the official host. Keep only sources that can
            ' actually serve that address (via a rewrite rule); otherwise the
            ' chain is decorative and every attempt retries the same blocked
            ' host. When nothing can serve it, fall through to a direct attempt.
            If item.IsAbsoluteUrl AndAlso candidates.Count > 0 Then
                Dim serving As New List(Of DownloadSource)
                For Each c In candidates
                    If c.CanServe(item.Url) Then serving.Add(c)
                Next
                If serving.Count > 0 Then candidates = serving
            End If

            Dim errors As New List(Of String)

            For Each src In candidates
                cancellation.ThrowIfCancellationRequested()
                For attempt As Integer = 1 To Math.Max(1, MaxRetriesPerSource)
                    result.Attempts += 1
                    Try
                        Dim url = ResolveUrl(item, src)
                        Dim bytes = FetchToFile(url, item, cancellation, progress, result)
                        result.Success = True
                        result.BytesDownloaded = bytes
                        result.UsedSource = src.Name
                        If chain IsNot Nothing Then chain.MarkWorking(src)
                        Return result
                    Catch ex As OperationCanceledException
                        Throw
                    Catch ex As Exception
                        errors.Add(src.Name & "#" & attempt & ": " & ex.Message)
                        If attempt < MaxRetriesPerSource Then Thread.Sleep(200 * attempt)
                    End Try
                Next
            Next

            ' Absolute-URL items still work when no chain matched.
            If candidates.Count = 0 AndAlso item.IsAbsoluteUrl Then
                result.Attempts += 1
                Try
                    Dim bytes = FetchToFile(item.Url, item, cancellation, progress, result)
                    result.Success = True
                    result.BytesDownloaded = bytes
                    result.UsedSource = "直连"
                    Return result
                Catch ex As Exception
                    errors.Add("直连: " & ex.Message)
                End Try
            ElseIf candidates.Count = 0 Then
                ' Relative address with no chain can never resolve; say so explicitly
                ' instead of returning a failure with an empty reason.
                errors.Add("没有可用的下载源（链 " & item.SourceChainKey & "），且地址不是绝对 URL：" & item.Url)
            End If

            result.Success = False
            result.ErrorMessage = String.Join(" | ", errors)
            Return result
        End Function

        Private Shared Function ResolveUrl(item As DownloadItem, src As DownloadSource) As String
            ' An absolute URL still has to be mapped onto the candidate's host;
            ' returning it verbatim would defeat the fallback chain entirely.
            If item.IsAbsoluteUrl Then
                If src Is Nothing Then Return item.Url
                Return src.Rewrite(item.Url)
            End If
            If src Is Nothing Then Throw New InvalidOperationException("需要下载源来解析相对地址：" & item.Url)
            Return src.BuildUrl(item.Url)
        End Function

        ''' <summary>Stream to disk with resume support. Returns final file length.</summary>
        Private Function FetchToFile(url As String, item As DownloadItem, cancellation As CancellationToken,
                                     progress As Action(Of Double, String), result As DownloadResult) As Long

            ' Hard concurrency bound: even if several callers run Download() at
            ' once, at most MaxConcurrency (<= 8) transfers are in flight. Without
            ' this the setting only bounded Parallel.For in DownloadBatch, and a
            ' direct concurrent caller could open unlimited sockets.
            _gate.Wait(cancellation)
            EnterTransfer()
            Try
                Return FetchToFileCore(url, item, cancellation, progress, result)
            Finally
                ExitTransfer()
                _gate.Release()
            End Try
        End Function

        Private Function FetchToFileCore(url As String, item As DownloadItem, cancellation As CancellationToken,
                                         progress As Action(Of Double, String), result As DownloadResult) As Long

            ' Download into a sidecar and publish it only once it is complete.
            ' Writing straight to TargetPath leaves a truncated jar behind when
            ' the connection drops mid-transfer, and nothing later notices: the
            ' fragment sits in the library folder looking like a real jar, and
            ' java dies with NoClassDefFoundError long after the install said
            ' it was done. A resumed transfer also belongs in the sidecar, so a
            ' half file can never be mistaken for a finished one.
            Dim partPath = item.TargetPath & ".part"

            Dim startAt As Long = 0
            If AllowResume AndAlso File.Exists(partPath) Then
                startAt = New FileInfo(partPath).Length
                If item.SizeHint >= 0 AndAlso startAt >= item.SizeHint Then
                    Try
                        File.Delete(partPath)
                    Catch
                    End Try
                    startAt = 0
                End If
            End If

            Dim req = DirectCast(WebRequest.Create(url), HttpWebRequest)
            req.Timeout = TimeoutMs
            req.ReadWriteTimeout = TimeoutMs
            req.UserAgent = "Lodestone/1.0"
            req.AllowAutoRedirect = True
            If startAt > 0 Then req.AddRange(startAt)

            Dim resp As HttpWebResponse = Nothing
            Try
                resp = DirectCast(req.GetResponse(), HttpWebResponse)

                ' Server ignored the range: restart from zero.
                If startAt > 0 AndAlso resp.StatusCode <> HttpStatusCode.PartialContent Then
                    startAt = 0
                End If

                result.WasResumed = startAt > 0

                Dim total = If(resp.ContentLength >= 0, startAt + resp.ContentLength, item.SizeHint)
                Dim buffer(81919) As Byte
                Dim written = startAt

                ' HttpWebRequest.ReadWriteTimeout does not reliably fire on this
                ' code path: a server that accepts the connection and then goes
                ' silent left Read() blocked for minutes, no exception, no retry,
                ' no progress. Enforce the deadline ourselves with an async read
                ' plus an explicit wait, and abort the request to unblock.
                Dim readTimeout = If(TimeoutMs > 0, TimeoutMs, 30000)

                Using netStream = resp.GetResponseStream()
                    Using fs As New FileStream(partPath, If(startAt > 0, FileMode.Append, FileMode.Create),
                                               FileAccess.Write, FileShare.None, 81920, False)
                        While True
                            cancellation.ThrowIfCancellationRequested()
                            Dim ar = netStream.BeginRead(buffer, 0, buffer.Length, Nothing, Nothing)
                            Dim waitHandle = ar.AsyncWaitHandle
                            Dim finished As Boolean
                            Try
                                finished = waitHandle.WaitOne(readTimeout)
                            Finally
                                waitHandle.Close()
                            End Try
                            If Not finished Then
                                Try
                                    req.Abort()
                                Catch
                                End Try
                                Throw New TimeoutException("读取停滞超过 " & readTimeout & " ms：" & url)
                            End If
                            Dim read = netStream.EndRead(ar)
                            If read <= 0 Then Exit While
                            fs.Write(buffer, 0, read)
                            written += read
                            _limiter.Consume(read)
                            If progress IsNot Nothing Then
                                Dim pct = If(total > 0, written * 100.0 / total, 0)
                                progress(Math.Min(99.9, pct), FormatBytes(written) & " / " & FormatBytes(total))
                            End If
                        End While
                    End Using
                End Using

                ' A short read means the server closed the stream early. Treat
                ' it as a failure; otherwise the launcher records a smaller
                ' file as a successful download.
                If item.SizeHint >= 0 AndAlso written <> item.SizeHint Then
                    Throw New InvalidDataException("大小不符：收到 " & written & " B，应为 " & item.SizeHint & " B")
                End If

                If Not String.IsNullOrWhiteSpace(item.ExpectedSha1) Then
                    Dim actual = ComputeSha1(partPath)
                    If Not String.Equals(actual, item.ExpectedSha1.Trim(), StringComparison.OrdinalIgnoreCase) Then
                        Try
                            File.Delete(partPath)
                        Catch
                        End Try
                        Throw New InvalidDataException("SHA1 校验失败：" & actual & " != " & item.ExpectedSha1)
                    End If
                End If

                ' Publish. Nothing short of a verified file reaches TargetPath.
                Try
                    If File.Exists(item.TargetPath) Then File.Delete(item.TargetPath)
                    File.Move(partPath, item.TargetPath)
                Catch ex As Exception
                    Throw New IOException("无法落盘 " & item.TargetPath & "：" & ex.Message, ex)
                End Try

                If progress IsNot Nothing Then progress(100, "下载完成 " & FormatBytes(written))

                Return written
            Finally
                If resp IsNot Nothing Then resp.Dispose()
            End Try
        End Function

        Public Shared Function ComputeSha1(filePath As String) As String
            Using sha As SHA1 = SHA1.Create()
                Using fs = File.OpenRead(filePath)
                    Dim hash = sha.ComputeHash(fs)
                    Dim sb As New StringBuilder(hash.Length * 2)
                    For Each b In hash
                        sb.Append(b.ToString("x2"))
                    Next
                    Return sb.ToString()
                End Using
            End Using
        End Function

        Public Shared Function FormatBytes(value As Long) As String
            If value < 0 Then Return "?"
            If value < 1024 Then Return value & " B"
            If value < 1024 * 1024 Then Return (value / 1024.0).ToString("F1") & " KB"
            If value < 1024L * 1024 * 1024 Then Return (value / 1024.0 / 1024).ToString("F1") & " MB"
            Return (value / 1024.0 / 1024 / 1024).ToString("F2") & " GB"
        End Function

        ''' <summary>
        ''' Download many files with bounded concurrency. Progress is weighted by
        ''' known size, falling back to an equal share when sizes are unknown.
        ''' </summary>
        Public Function DownloadBatch(items As IList(Of DownloadItem), cancellation As CancellationToken,
                                      Optional progress As Action(Of Double, String) = Nothing) As List(Of DownloadResult)

            If items Is Nothing Then Throw New ArgumentNullException(NameOf(items))
            Dim results As New List(Of DownloadResult)
            If items.Count = 0 Then Return results

            Dim totalKnown As Long = 0
            Dim unknownCount As Integer = 0
            For Each it In items
                If it.SizeHint > 0 Then totalKnown += it.SizeHint Else unknownCount += 1
            Next

            ' Give unknown-size items an average share of the known total.
            Dim shareForUnknown As Double = If(unknownCount > 0 AndAlso totalKnown > 0,
                                               totalKnown / Math.Max(1, items.Count - unknownCount), 1.0)
            Dim completedBytes As New List(Of Long)()
            For i = 0 To items.Count - 1
                completedBytes.Add(0)
            Next
            Dim gate As New Object()

            Dim options As New Threading.Tasks.ParallelOptions With {.CancellationToken = cancellation, .MaxDegreeOfParallelism = EffectiveConcurrency}
            Dim parallelResults As New List(Of DownloadResult)()

            Try
                Threading.Tasks.Parallel.For(0, items.Count, options,
                    Sub(idx)
                        Dim it = items(idx)
                        Dim lastReported As Long = 0
                        Dim r = Download(it, cancellation,
                                         Sub(pct, msg)
                                             SyncLock gate
                                                 Dim weight = If(it.SizeHint > 0, CDbl(it.SizeHint), shareForUnknown)
                                                 Dim portion = If(it.SizeHint > 0, weight, weight * pct / 100.0)
                                                 completedBytes(idx) = CLng(portion)
                                                 If progress IsNot Nothing AndAlso completedBytes(idx) - lastReported > 65536 Then
                                                     lastReported = completedBytes(idx)
                                                     Dim done = 0R
                                                     For Each v In completedBytes
                                                         done += v
                                                     Next
                                                     Dim total = Math.Max(1.0, totalKnown + shareForUnknown * unknownCount)
                                                     progress(Math.Min(99.9, done * 100.0 / total), msg)
                                                 End If
                                             End SyncLock
                                         End Sub)
                        SyncLock gate
                            parallelResults.Add(r)
                        End SyncLock
                    End Sub)
            Catch ex As OperationCanceledException
                Throw
            End Try

            results.AddRange(parallelResults)
            If progress IsNot Nothing Then progress(100, "全部完成 (" & results.FindAll(Function(x) x.Success).Count & "/" & items.Count & ")")
            Return results
        End Function

    End Class

    ''' <summary>Single-file download as a cancellable task.</summary>
    Public Class DownloadFileTask
        Inherits GameTask

        Private ReadOnly _downloader As Downloader
        Private ReadOnly _item As DownloadItem

        Public Property Result As DownloadResult

        Public Sub New(name As String, cancellation As CancellationToken, downloader As Downloader, item As DownloadItem)
            MyBase.New(name, cancellation)
            If downloader Is Nothing Then Throw New ArgumentNullException(NameOf(downloader))
            If item Is Nothing Then Throw New ArgumentNullException(NameOf(item))
            _downloader = downloader
            _item = item
        End Sub

        Protected Overrides Sub RunCore()
            Result = _downloader.Download(_item, Cancellation, Sub(p, m) Report(p, m))
            If Result Is Nothing OrElse Not Result.Success Then
                Throw New InvalidOperationException("下载失败：" & If(Result Is Nothing, "无结果", Result.ErrorMessage))
            End If
        End Sub

    End Class

    ''' <summary>Batch download as one task, progress weighted by file size.</summary>
    Public Class DownloadBatchTask
        Inherits GameTask

        Private ReadOnly _downloader As Downloader
        Private ReadOnly _items As IList(Of DownloadItem)

        Public Property Results As List(Of DownloadResult)

        Public Sub New(name As String, cancellation As CancellationToken, downloader As Downloader, items As IList(Of DownloadItem))
            MyBase.New(name, cancellation)
            If downloader Is Nothing Then Throw New ArgumentNullException(NameOf(downloader))
            _downloader = downloader
            _items = items
        End Sub

        Protected Overrides Sub RunCore()
            Results = _downloader.DownloadBatch(_items, Cancellation, Sub(p, m) Report(p, m))
            Dim failed = Results.FindAll(Function(x) Not x.Success)
            If failed.Count > 0 Then
                Throw New InvalidOperationException(failed.Count & " 个文件下载失败，首个：" & failed(0).ErrorMessage)
            End If
        End Sub

    End Class

End Namespace
