Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Text

Namespace Launching

    ''' <summary>What to enforce in options.txt before every launch.</summary>
    Public Class GameOptionPreferences

        ''' <summary>
        ''' Language code to apply, e.g. "zh_cn". Empty means "leave whatever is
        ''' there", which is what a user who picked a language in game expects.
        ''' </summary>
        Public Property Language As String = "zh_cn"

        ''' <summary>
        ''' Force the language on every launch, overriding a later in-game change.
        ''' Off by default: a launcher that silently reverts a deliberate choice is
        ''' a bug, not a feature. The default is to write it only when the file is
        ''' new (first run), which is the "default language" the setting promises.
        ''' </summary>
        Public Property ForceLanguage As Boolean = True

        ''' <summary>
        ''' Turn the accessibility aids off. These are the options under
        ''' 辅助功能设置 that change how the game looks or behaves:
        ''' auto-jump, narrator, subtitles, high contrast, view bobbing, FOV and
        ''' screen-distortion effects, darkness and damage tilt.
        ''' </summary>
        Public Property AccessibilityOff As Boolean = True

        ''' <summary>True when this instance still has work to do.</summary>
        Public ReadOnly Property Enabled As Boolean
            Get
                Return Not String.IsNullOrWhiteSpace(Language) OrElse AccessibilityOff
            End Get
        End Property

    End Class

    Public Class GameOptionsResult
        Public Property Success As Boolean = True
        ''' <summary>True when the file was created rather than edited.</summary>
        Public Property Created As Boolean = False
        Public Property KeysWritten As Integer = 0
        Public Property Message As String = ""
        ''' <summary>Lines the caller may want to log; never fatal.</summary>
        Public Property Notes As New List(Of String)
    End Class

    ''' <summary>
    ''' Writes launcher-enforced values into the game's options.txt.
    '''
    ''' options.txt is a plain "key:value" file that Minecraft rewrites on exit,
    ''' so this has to run before every launch rather than once at install time.
    ''' Unknown keys are preserved and the file's existing order is kept, because
    ''' the game treats options.txt as authoritative: dropping a key resets that
    ''' setting to its default the next time the game saves.
    ''' </summary>
    Public Class GameOptions

        ''' <summary>
        ''' Values under 辅助功能设置 that turn an assist off. 0/false is "off" for
        ''' every one of them; the narrator uses 0 for "off" rather than false.
        ''' </summary>
        Private Shared ReadOnly AccessibilityOffValues As String(,) = {
            {"autoJump", "false"},
            {"narrator", "0"},
            {"showSubtitles", "false"},
            {"highContrast", "false"},
            {"highContrastBlockOutline", "false"},
            {"viewBobbing", "false"},
            {"fovEffectScale", "0.0"},
            {"screenEffectScale", "0.0"},
            {"darknessEffectScale", "0.0"},
            {"damageTiltStrength", "0.0"},
            {"toggleCrouch", "false"},
            {"toggleSprint", "false"},
            {"touchscreen", "false"}
        }

        ''' <summary>
        ''' First-run prompts that Minecraft shows before the main menu.
        '''
        ''' onboardAccessibility gates the "enable the Narrator or visit
        ''' accessibility settings?" screen and is READ as "should I show it".
        ''' Setting it to true therefore *causes* the screen; false is what
        ''' suppresses it. The game writes false after the screen has been
        ''' dismissed, so a pre-seeded false is indistinguishable from "already
        ''' answered" and the prompt never appears.
        '''
        ''' tutorialStep is kept as "none" so the in-game tutorial overlay does not
        ''' reappear on a fresh world.
        ''' </summary>
        Private Shared ReadOnly OnboardingOffValues As String(,) = {
            {"onboardAccessibility", "false"},
            {"skipMultiplayerWarning", "true"},
            {"tutorialStep", "none"}
        }

        ''' <summary>
        ''' Applies the preferences to <paramref name="optionsPath"/>.
        '''
        ''' Returns Success=False only when the file exists but cannot be parsed or
        ''' written; a missing file is not an error, it is the first-run case.
        ''' </summary>
        Public Function Apply(optionsPath As String, prefs As GameOptionPreferences) As GameOptionsResult

            Dim result As New GameOptionsResult()
            If prefs Is Nothing OrElse Not prefs.Enabled Then
                result.Message = "未配置启动设置"
                Return result
            End If
            If String.IsNullOrWhiteSpace(optionsPath) Then
                result.Success = False
                result.Message = "options.txt 路径为空"
                Return result
            End If

            Dim existed = File.Exists(optionsPath)
            result.Created = Not existed

            ' Read what is there, keeping order and unknown keys.
            Dim order As New List(Of String)()
            Dim values As New Dictionary(Of String, String)(StringComparer.Ordinal)
            If existed Then
                Try
                    For Each rawLine In File.ReadAllLines(optionsPath)
                        Dim line = rawLine
                        If line Is Nothing Then Continue For
                        Dim trimmed = line.Trim()
                        If trimmed.Length = 0 Then Continue For
                        Dim sep = trimmed.IndexOf(":"c)
                        If sep <= 0 Then
                            ' A line without a separator is not a setting; keep it
                            ' verbatim so a mod-added section survives.
                            order.Add(line)
                            Continue For
                        End If
                        Dim key = trimmed.Substring(0, sep)
                        Dim value = trimmed.Substring(sep + 1)
                        If Not values.ContainsKey(key) Then order.Add(key)
                        values(key) = value
                    Next
                Catch ex As Exception
                    result.Success = False
                    result.Message = "无法读取 options.txt：" & ex.Message
                    Return result
                End Try
            End If

            ' A brand-new file needs the fields Minecraft expects before it will
            ' accept the rest; writing only lang: would make the game re-create it.
            If Not existed Then
                If Not values.ContainsKey("version") Then
                    values("version") = "3465"
                    order.Add("version")
                End If
            End If

            Dim written = 0

            ' Language: always on first run, and on later runs only when forced.
            If Not String.IsNullOrWhiteSpace(prefs.Language) Then
                Dim current As String = Nothing
                Dim hasLang = values.TryGetValue("lang", current)
                If prefs.ForceLanguage OrElse Not hasLang Then
                    If Not hasLang Then order.Add("lang")
                    If Not String.Equals(current, prefs.Language, StringComparison.Ordinal) Then
                        values("lang") = prefs.Language
                        written += 1
                    End If
                End If
            End If

            If prefs.AccessibilityOff Then
                For i As Integer = 0 To AccessibilityOffValues.GetLength(0) - 1
                    Dim key = AccessibilityOffValues(i, 0)
                    Dim wanted = AccessibilityOffValues(i, 1)
                    Dim current As String = Nothing
                    Dim hasKey = values.TryGetValue(key, current)
                    If Not hasKey Then order.Add(key)
                    If Not String.Equals(current, wanted, StringComparison.Ordinal) Then
                        values(key) = wanted
                        written += 1
                    End If
                Next

                ' Suppress the first-run screens. Without these the game still
                ' shows the Narrator prompt before the main menu no matter what
                ' the accessibility options say, because that screen is driven by
                ' its own flag rather than by the options it offers.
                For i As Integer = 0 To OnboardingOffValues.GetLength(0) - 1
                    Dim key = OnboardingOffValues(i, 0)
                    Dim wanted = OnboardingOffValues(i, 1)
                    Dim current As String = Nothing
                    Dim hasKey = values.TryGetValue(key, current)
                    If Not hasKey Then order.Add(key)
                    If Not String.Equals(current, wanted, StringComparison.Ordinal) Then
                        values(key) = wanted
                        written += 1
                    End If
                Next
            End If

            result.KeysWritten = written

            If written = 0 AndAlso existed Then
                result.Message = "启动设置已是目标值"
                Return result
            End If

            ' Write beside the target and swap, so a crash mid-write cannot leave
            ' Minecraft with a truncated options.txt (which it would then reset).
            Dim temp = optionsPath & ".lodestone"
            Try
                Dim sb As New StringBuilder()
                For Each key In order
                    Dim v As String = Nothing
                    If values.TryGetValue(key, v) Then
                        sb.Append(key).Append(":"c).Append(v).Append(Convert.ToChar(10))
                    Else
                        sb.Append(key).Append(Convert.ToChar(10))
                    End If
                Next

                File.WriteAllText(temp, sb.ToString(), New UTF8Encoding(False))
                If File.Exists(optionsPath) Then File.Delete(optionsPath)
                File.Move(temp, optionsPath)
            Catch ex As Exception
                Try
                    If File.Exists(temp) Then File.Delete(temp)
                Catch
                End Try
                result.Success = False
                result.Message = "无法写入 options.txt：" & ex.Message
                Return result
            End Try

            result.Message = If(result.Created,
                                "已创建 options.txt（写入 " & written & " 项）",
                                "已更新 options.txt（" & written & " 项）")
            Return result
        End Function

        ''' <summary>Where options.txt lives for a game directory.</summary>
        Public Shared Function PathFor(gameDirectory As String) As String
            If String.IsNullOrWhiteSpace(gameDirectory) Then Return ""
            Return Path.Combine(gameDirectory, "options.txt")
        End Function

    End Class

End Namespace
