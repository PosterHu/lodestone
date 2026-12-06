Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Text
Imports System.Windows
Imports System.Windows.Controls
Imports System.Windows.Media
Imports Lodestone.Crash

Namespace Lodestone.UI

    ''' <summary>
    ''' Crash report window shown after a game run ends badly.
    ''' <para>
    ''' The analyzer already produces the answer (Title / Advice / Evidence); this
    ''' window exists because burying it in the log meant nobody read it. It shows
    ''' the verdict first and the raw evidence underneath, so the common case is one
    ''' glance and the hard case still has the material to escalate.
    ''' </para>
    ''' </summary>
    Public Class CrashDialog
        Inherits Window

        ' All colours are resolved from the shared theme dictionary at runtime.
        ' Keeping them as role lookups (instead of literal brushes) lets the
        ' crash window follow the same light/dark palette as the main window.
        Private Shared Ink As SolidColorBrush
        Private Shared Muted As SolidColorBrush
        Private Shared Faint As SolidColorBrush
        Private Shared PanelBg As SolidColorBrush
        Private Shared BorderInk As SolidColorBrush

        Private Shared Sub RefreshRoleBrushes()
            Ink = RoleBrush("TextPrimaryBrush")
            Muted = RoleBrush("TextSecondaryBrush")
            Faint = RoleBrush("TextMutedBrush")
            PanelBg = RoleBrush("CardAltBackgroundBrush")
            BorderInk = RoleBrush("CardBorderBrush")
        End Sub

        Private Shared Function RoleBrush(role As String) As SolidColorBrush
            If Application.Current IsNot Nothing Then
                Dim found = TryCast(Application.Current.FindResource(role), SolidColorBrush)
                If found IsNot Nothing Then Return found
            End If
            ' Fallback for a standalone render where no Application resources exist.
            Return New SolidColorBrush(Colors.Gray)
        End Function

        Private ReadOnly _report As CrashReport
        Private ReadOnly _exitCode As Integer
        Private ReadOnly _logPath As String

        Public Sub New(owner As Window, report As CrashReport, exitCode As Integer,
                       ranFor As TimeSpan, logPath As String)
            RefreshRoleBrushes()
            _report = report
            _exitCode = exitCode
            _logPath = logPath

            If owner IsNot Nothing Then Owner = owner
            Title = "游戏崩溃"
            Width = 620
            Height = 520
            MinWidth = 480
            MinHeight = 360
            WindowStartupLocation = WindowStartupLocation.CenterOwner
            Background = RoleBrush("WindowBackgroundBrush")
            ShowInTaskbar = False

            Content = BuildBody(ranFor)
        End Sub

        Private Function BuildBody(ranFor As TimeSpan) As UIElement
            Dim grid As New Grid With {.Margin = New Thickness(20, 18, 20, 16)}
            grid.RowDefinitions.Add(New RowDefinition With {.Height = GridLength.Auto})
            grid.RowDefinitions.Add(New RowDefinition With {.Height = GridLength.Auto})
            grid.RowDefinitions.Add(New RowDefinition With {.Height = New GridLength(1, GridUnitType.Star)})
            grid.RowDefinitions.Add(New RowDefinition With {.Height = GridLength.Auto})

            ' --- headline ---------------------------------------------------
            Dim head As New StackPanel

            Dim hasAnswer = _report IsNot Nothing AndAlso _report.HasAnswer
            Dim headlineText = If(hasAnswer, _report.Title, "未能确定崩溃原因")
            ' The verdict is a warm accent (advice found) or the danger colour
            ' (no answer), both from the active theme rather than literals.
            Dim headlineBrush = If(hasAnswer,
                CType(Application.Current.FindResource("BadgeForgeTextBrush"), SolidColorBrush),
                CType(Application.Current.FindResource("DangerBrush"), SolidColorBrush))

            head.Children.Add(New TextBlock With {
                .Text = headlineText,
                .FontSize = 19,
                .FontWeight = FontWeights.SemiBold,
                .Foreground = headlineBrush,
                .TextWrapping = TextWrapping.Wrap
            })

            Dim confidenceText = If(hasAnswer, ConfidenceLabel(_report.Confidence), "")
            Dim metaText = "退出码 " & _exitCode & "  ·  运行 " & FormatDuration(ranFor)
            If confidenceText.Length > 0 Then metaText = confidenceText & "  ·  " & metaText

            head.Children.Add(New TextBlock With {
                .Text = metaText,
                .FontSize = 11,
                .Foreground = Faint,
                .Margin = New Thickness(0, 6, 0, 0)
            })

            ' --- which mod -------------------------------------------------
            ' "模组冲突" alone leaves the user hunting through a 2000-line log.
            ' Naming the mod is the actionable half of the answer, so it gets its
            ' own line rather than being buried in the advice paragraph.
            If _report IsNot Nothing AndAlso _report.LikelyMod IsNot Nothing Then
                Dim culprit = _report.LikelyMod
                Dim culpritPanel As New StackPanel With {.Margin = New Thickness(0, 12, 0, 0)}

                culpritPanel.Children.Add(New TextBlock With {
                    .Text = "指向的模组：" & culprit.ToString(),
                    .FontSize = 13,
                    .FontWeight = FontWeights.SemiBold,
                    .Foreground = Ink,
                    .TextWrapping = TextWrapping.Wrap
                })

                If Not String.IsNullOrEmpty(culprit.Reason) Then
                    culpritPanel.Children.Add(New TextBlock With {
                        .Text = culprit.Reason,
                        .FontSize = 11,
                        .Foreground = Faint,
                        .Margin = New Thickness(0, 3, 0, 0),
                        .TextWrapping = TextWrapping.Wrap
                    })
                End If

                ' The jar path is what the user actually has to delete or
                ' update; the display name alone does not tell them where.
                If Not String.IsNullOrEmpty(culprit.JarPath) Then
                    culpritPanel.Children.Add(New TextBlock With {
                        .Text = culprit.JarPath,
                        .FontSize = 11,
                        .Foreground = Faint,
                        .Margin = New Thickness(0, 3, 0, 0),
                        .TextWrapping = TextWrapping.Wrap
                    })
                End If

                If culprit.Evidence.Count > 0 Then
                    culpritPanel.Children.Add(New TextBlock With {
                        .Text = "日志依据：" & culprit.Evidence(0),
                        .FontSize = 11,
                        .Foreground = Faint,
                        .Margin = New Thickness(0, 3, 0, 0),
                        .TextWrapping = TextWrapping.Wrap,
                        .FontFamily = New Media.FontFamily("Consolas, Courier New")
                    })
                End If

                ' Other candidates are worth listing when there are several:
                ' a conflict often involves two mods.
                If _report.ModCulprits.Count > 1 Then
                    Dim others = New List(Of String)()
                    For i As Integer = 1 To Math.Min(3, _report.ModCulprits.Count - 1)
                        others.Add(_report.ModCulprits(i).ToString())
                    Next
                    If others.Count > 0 Then
                        culpritPanel.Children.Add(New TextBlock With {
                            .Text = "其他可能：" & String.Join("、", others.ToArray()),
                            .FontSize = 11,
                            .Foreground = Faint,
                            .Margin = New Thickness(0, 5, 0, 0),
                            .TextWrapping = TextWrapping.Wrap
                        })
                    End If
                End If

                head.Children.Add(culpritPanel)
            End If

            Grid.SetRow(head, 0)
            grid.Children.Add(head)

            ' --- advice -----------------------------------------------------
            Dim adviceText = If(hasAnswer, _report.Advice,
                                "分析没有匹配到已知的崩溃特征。下面是日志末尾，可以据此排查，或把日志发到社区求助。")

            Dim adviceBox As New Border With {
                .Background = PanelBg,
                .CornerRadius = New CornerRadius(8),
                .Padding = New Thickness(14, 12, 14, 12),
                .Margin = New Thickness(0, 14, 0, 0)
            }
            adviceBox.Child = New TextBlock With {
                .Text = adviceText,
                .FontSize = 13,
                .LineHeight = 21,
                .Foreground = Ink,
                .TextWrapping = TextWrapping.Wrap
            }
            Grid.SetRow(adviceBox, 1)
            grid.Children.Add(adviceBox)

            ' --- evidence / log tail ----------------------------------------
            Dim detail As New TabControl With {
                .Margin = New Thickness(0, 14, 0, 0),
                .Background = Brushes.Transparent,
                .BorderThickness = New Thickness(0)
            }

            Dim evidenceTab As New TabItem With {.Header = "证据"}
            evidenceTab.Content = BuildEvidence()
            detail.Items.Add(evidenceTab)

            Dim logTab As New TabItem With {.Header = "日志末尾"}
            logTab.Content = BuildLogTail()
            detail.Items.Add(logTab)

            Grid.SetRow(detail, 2)
            grid.Children.Add(detail)

            ' --- buttons ----------------------------------------------------
            Dim buttons As New StackPanel With {
                .Orientation = Orientation.Horizontal,
                .HorizontalAlignment = HorizontalAlignment.Right,
                .Margin = New Thickness(0, 14, 0, 0)
            }

            Dim openLog As New Button With {
                .Content = "打开日志文件夹",
                .Padding = New Thickness(12, 6, 12, 6),
                .Margin = New Thickness(0, 0, 8, 0),
                .IsEnabled = Not String.IsNullOrEmpty(_logPath)
            }
            AddHandler openLog.Click, Sub(s, e) OpenLogFolder()

            Dim copy As New Button With {
                .Content = "复制报告",
                .Padding = New Thickness(12, 6, 12, 6),
                .Margin = New Thickness(0, 0, 8, 0)
            }
            AddHandler copy.Click, Sub(s, e) CopyReport()

            Dim close As New Button With {
                .Content = "关闭",
                .Width = 88,
                .Padding = New Thickness(12, 6, 12, 6),
                .IsDefault = True,
                .IsCancel = True
            }
            ' Me.Close() rather than Close(): the bare name fails to bind here
            ' (BC30454) because the lambda's parameter list confuses overload
            ' resolution against Window.Close.
            AddHandler close.Click, Sub(s, e) Me.Close()

            buttons.Children.Add(openLog)
            buttons.Children.Add(copy)
            buttons.Children.Add(close)
            Grid.SetRow(buttons, 3)
            grid.Children.Add(buttons)

            Return grid
        End Function

        Private Function BuildEvidence() As UIElement
            Dim items = If(_report Is Nothing, Nothing, _report.Evidence)
            If items Is Nothing OrElse items.Count = 0 Then
                Return MakeScroller(New TextBlock With {
                    .Text = "没有提取到具体证据行。",
                    .Foreground = Faint,
                    .FontSize = 12,
                    .Margin = New Thickness(10)
                })
            End If

            Dim list As New ListBox With {
                .Background = Brushes.Transparent,
                .BorderThickness = New Thickness(0),
                .Foreground = Ink
            }
            ' Attached properties cannot be set inside a VB object initializer
            ' (BC30984), so this one goes on its own line.
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled)
            For Each item In items
                list.Items.Add(New TextBlock With {
                    .Text = "第 " & item.LineNumber & " 行  ·  " & item.Pattern & Environment.NewLine & item.MatchedText,
                    .FontFamily = New FontFamily("Consolas"),
                    .FontSize = 11,
                    .Foreground = Muted,
                    .TextWrapping = TextWrapping.Wrap,
                    .Margin = New Thickness(2, 6, 2, 6)
                })
            Next
            Return MakeScroller(list)
        End Function

        Private Function BuildLogTail() As UIElement
            Dim tail = ReadLogTail(12000)
            If String.IsNullOrEmpty(tail) Then
                Return MakeScroller(New TextBlock With {
                    .Text = "日志文件不可读，或路径为空。",
                    .Foreground = Faint,
                    .FontSize = 12,
                    .Margin = New Thickness(10)
                })
            End If

            Return MakeScroller(New TextBox With {
                .Text = tail,
                .IsReadOnly = True,
                .AcceptsReturn = True,
                .BorderThickness = New Thickness(0),
                .Background = Brushes.Transparent,
                .Foreground = Muted,
                .FontFamily = New FontFamily("Consolas"),
                .FontSize = 11,
                .TextWrapping = TextWrapping.NoWrap,
                .VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                .HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
            })
        End Function

        ''' <summary>
        ''' Wrap content in the same dark card the rest of the window uses. TabItem
        ''' content gets no styling from the main window's resource dictionary, so it
        ''' has to be applied here or the pane renders on white.
        ''' </summary>
        Private Shared Function MakeScroller(inner As UIElement) As UIElement
            Dim border As New Border With {
                .Background = PanelBg,
                .BorderBrush = BorderInk,
                .BorderThickness = New Thickness(1),
                .CornerRadius = New CornerRadius(6)
            }
            Dim scroller As New ScrollViewer With {
                .VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                .HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                .Padding = New Thickness(8),
                .Content = inner
            }
            border.Child = scroller
            Return border
        End Function

        ''' <summary>Last N chars of the log; a full log can be many MB.</summary>
        Private Function ReadLogTail(maxChars As Integer) As String
            Try
                If String.IsNullOrEmpty(_logPath) OrElse Not File.Exists(_logPath) Then Return ""
                Dim text = File.ReadAllText(_logPath, Encoding.UTF8)
                If text.Length <= maxChars Then Return text
                ' Trim to the last newline so the first visible line is not a
                ' fragment of a longer one.
                Dim start = text.Length - maxChars
                ' ControlChars is not reachable with MyType=Empty in this project
                ' (BC30451), so use the char code directly.
                Dim nextBreak = text.IndexOf(Convert.ToChar(10), start)
                If nextBreak > 0 AndAlso nextBreak + 1 < text.Length Then start = nextBreak + 1
                Return "…（仅显示最后 " & maxChars & " 个字符）" & Environment.NewLine & text.Substring(start)
            Catch
                Return ""
            End Try
        End Function

        Private Sub OpenLogFolder()
            Try
                Dim target = If(File.Exists(_logPath), Path.GetDirectoryName(_logPath), "")
                If String.IsNullOrEmpty(target) OrElse Not Directory.Exists(target) Then Return
                Diagnostics.Process.Start("explorer.exe", Convert.ToChar(34) & target & Convert.ToChar(34))
            Catch
            End Try
        End Sub

        ''' <summary>
        ''' Copy plain text for pasting into Discord / an issue. Kept terse on purpose:
        ''' the same text lands in the log, so the two read alike.
        ''' </summary>
        Private Sub CopyReport()
            Try
                Dim sb As New StringBuilder()
                sb.AppendLine("=== Lodestone 崩溃报告 ===")
                sb.AppendLine("退出码：" & _exitCode)
                If _report IsNot Nothing Then
                    sb.AppendLine("判定：" & If(_report.HasAnswer, _report.Title, "未能确定"))
                    sb.AppendLine("置信度：" & ConfidenceLabel(_report.Confidence))
                    sb.AppendLine()
                    sb.AppendLine(_report.Advice)
                    If _report.Evidence.Count > 0 Then
                        sb.AppendLine()
                        sb.AppendLine("--- 证据 ---")
                        For Each item In _report.Evidence
                            sb.AppendLine("第 " & item.LineNumber & " 行 [" & item.Pattern & "] " & item.MatchedText)
                        Next
                    End If
                End If
                Clipboard.SetText(sb.ToString())
                Title = "游戏崩溃（已复制）"
            Catch
                ' Clipboard can be locked by another app; not worth an error dialog.
            End Try
        End Sub

        Private Shared Function ConfidenceLabel(c As Confidence) As String
            Select Case c
                Case Confidence.Certain : Return "判定确定"
                Case Confidence.Likely : Return "很可能"
                Case Else : Return "推测"
            End Select
        End Function

        Private Shared Function FormatDuration(span As TimeSpan) As String
            If span.TotalHours >= 1 Then
                Return CInt(Math.Floor(span.TotalHours)) & " 小时 " & span.Minutes & " 分"
            End If
            If span.TotalMinutes >= 1 Then
                Return CInt(Math.Floor(span.TotalMinutes)) & " 分 " & span.Seconds & " 秒"
            End If
            Return CInt(Math.Max(0, span.TotalSeconds)) & " 秒"
        End Function

    End Class

End Namespace
