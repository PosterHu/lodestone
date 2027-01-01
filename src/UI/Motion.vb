Imports System
Imports System.Windows
Imports System.Windows.Media
Imports System.Windows.Media.Animation

Namespace Lodestone.UI

    ''' <summary>
    ''' Small, shared entrance-motion helper. Every animated element gets a
    ''' render-only TranslateTransform and a short fade; layout is never touched.
    ''' Motion.Enabled mirrors LauncherConfig.AnimateUi; when it is off (or the
    ''' element is not on screen yet) AnimateIn simply resets the element so
    ''' switching is instant and deterministic.
    ''' </summary>
    Friend Module Motion

        Public Property Enabled As Boolean = True

        Private ReadOnly Ease As New CubicEase With {.EasingMode = EasingMode.EaseOut}

        ''' <summary>
        ''' Fade an element from 0 to 1 while sliding it from (offsetX, offsetY)
        ''' to its resting position. Call after the element has been made Visible.
        ''' </summary>
        Public Sub AnimateIn(el As FrameworkElement, Optional offsetX As Double = 0, Optional offsetY As Double = 8,
                             Optional ms As Integer = 170, Optional delayMs As Integer = 0)
            If el Is Nothing Then Return
            If Not Enabled OrElse Not el.IsLoaded OrElse el.Visibility <> Visibility.Visible Then
                Reset(el)
                Return
            End If

            Dim tt = TryCast(el.RenderTransform, TranslateTransform)
            If tt Is Nothing Then
                tt = New TranslateTransform()
                el.RenderTransform = tt
            End If
            el.Opacity = 0.0
            tt.X = offsetX
            tt.Y = offsetY

            Dim d = New Duration(TimeSpan.FromMilliseconds(Math.Max(1, ms)))
            Dim begin = If(delayMs > 0, TimeSpan.FromMilliseconds(delayMs), TimeSpan.Zero)
            el.BeginAnimation(UIElement.OpacityProperty,
                              New DoubleAnimation(0.0, 1.0, d) With {.EasingFunction = Ease, .BeginTime = begin})
            If offsetX <> 0 Then
                tt.BeginAnimation(TranslateTransform.XProperty,
                                  New DoubleAnimation(offsetX, 0.0, d) With {.EasingFunction = Ease, .BeginTime = begin})
            End If
            If offsetY <> 0 Then
                tt.BeginAnimation(TranslateTransform.YProperty,
                                  New DoubleAnimation(offsetY, 0.0, d) With {.EasingFunction = Ease, .BeginTime = begin})
            End If
        End Sub

        ''' <summary>Cancel any running entrance animation and restore the resting state.</summary>
        Public Sub Reset(el As FrameworkElement)
            If el Is Nothing Then Return
            el.BeginAnimation(UIElement.OpacityProperty, Nothing)
            el.Opacity = 1.0
            Dim tt = TryCast(el.RenderTransform, TranslateTransform)
            If tt IsNot Nothing Then
                tt.BeginAnimation(TranslateTransform.XProperty, Nothing)
                tt.BeginAnimation(TranslateTransform.YProperty, Nothing)
                tt.X = 0
                tt.Y = 0
            End If
        End Sub

    End Module

End Namespace
