Imports System
Imports System.Windows
Imports System.Windows.Controls
Imports System.Windows.Input
Imports System.Windows.Media

Namespace Lodestone.UI

    ''' <summary>
    ''' A single-line text prompt.
    ''' <para>
    ''' Built in code rather than called through Microsoft.VisualBasic.Interaction.InputBox:
    ''' that one is a WinForms dialog, which drags WinForms into a WPF app and looks
    ''' nothing like the rest of this window. This keeps the dark palette and needs
    ''' no extra reference.
    ''' </para>
    ''' <para>
    ''' Returns Nothing when the user cancels, which callers must treat as "do
    ''' nothing" rather than "empty name".
    ''' </para>
    ''' </summary>
    Public Class PromptDialog
        Inherits Window

        Private ReadOnly _box As TextBox

        Private Shared Function RoleBrush(role As String) As Brush
            If Application.Current IsNot Nothing Then
                Dim found = TryCast(Application.Current.FindResource(role), Brush)
                If found IsNot Nothing Then Return found
            End If
            Return Brushes.Gray
        End Function

        Public ReadOnly Property Value As String
            Get
                Return If(_box.Text, "").Trim()
            End Get
        End Property

        Public Sub New(title As String, label As String, initial As String, okText As String, Optional hint As String = "")
            Title = title
            Width = 420
            SizeToContent = SizeToContent.Height
            ResizeMode = ResizeMode.NoResize
            WindowStartupLocation = WindowStartupLocation.CenterOwner
            ' Centred, rounded card with a soft shadow (PCL2 dialog language).
            WindowStyle = WindowStyle.None
            AllowsTransparency = True
            Background = Brushes.Transparent
            Foreground = RoleBrush("TextPrimaryBrush")
            ShowInTaskbar = False

            Dim card As New Border With {
                .Background = RoleBrush("CardBackgroundBrush"),
                .BorderBrush = RoleBrush("CardBorderBrush"),
                .BorderThickness = New Thickness(1),
                .CornerRadius = New CornerRadius(8),
                .Margin = New Thickness(14),
                .Padding = New Thickness(18, 16, 18, 14)
            }
            card.Effect = New System.Windows.Media.Effects.DropShadowEffect With {
                .Color = Colors.Black, .BlurRadius = 18, .ShadowDepth = 3, .Opacity = 0.28
            }

            Dim root As New StackPanel()

            root.Children.Add(New TextBlock With {
                .Text = label,
                .FontSize = 12,
                .Foreground = RoleBrush("TextSecondaryBrush"),
                .Margin = New Thickness(0, 0, 0, 6)
            })

            _box = New TextBox With {
                .Text = If(initial, ""),
                .FontSize = 14,
                .Padding = New Thickness(8, 6, 8, 6),
                .Background = RoleBrush("InputBackgroundBrush"),
                .Foreground = RoleBrush("TextPrimaryBrush"),
                .BorderBrush = RoleBrush("InputBorderBrush"),
                .BorderThickness = New Thickness(1),
                .CaretBrush = RoleBrush("CaretBrush")
            }
            root.Children.Add(_box)

            If Not String.IsNullOrEmpty(hint) Then
                root.Children.Add(New TextBlock With {
                    .Text = hint,
                    .FontSize = 11,
                    .TextWrapping = TextWrapping.Wrap,
                    .Foreground = RoleBrush("TextMutedBrush"),
                    .Margin = New Thickness(0, 7, 0, 0)
                })
            End If

            Dim buttons As New StackPanel With {
                .Orientation = Orientation.Horizontal,
                .HorizontalAlignment = HorizontalAlignment.Right,
                .Margin = New Thickness(0, 14, 0, 0)
            }

            Dim cancel As New Button With {
                .Content = "取消",
                .Width = 84,
                .Padding = New Thickness(10, 6, 10, 6),
                .Margin = New Thickness(0, 0, 8, 0),
                .IsCancel = True
            }
            AddHandler cancel.Click, Sub(s, e) DialogResult = False

            Dim ok As New Button With {
                .Content = If(okText, "确定"),
                .Width = 84,
                .Padding = New Thickness(10, 6, 10, 6),
                .IsDefault = True
            }
            If Application.Current IsNot Nothing Then
                cancel.SetResourceReference(StyleProperty, "PclButton")
                ok.SetResourceReference(StyleProperty, "PclPrimaryButton")
            End If
            AddHandler ok.Click, Sub(s, e)
                                     ' An empty name can only fail downstream; refuse
                                     ' it here where the user can still fix it.
                                     If Value.Length = 0 Then
                                         MessageBox.Show(Me, "名称不能为空。", Title,
                                                         MessageBoxButton.OK, MessageBoxImage.Information)
                                         Return
                                     End If
                                     DialogResult = True
                                 End Sub

            buttons.Children.Add(cancel)
            buttons.Children.Add(ok)
            root.Children.Add(buttons)

            card.Child = root
            Content = card

            ' Select the existing text so renaming can start by just typing.
            AddHandler Loaded, Sub(s, e)
                                   _box.Focus()
                                   _box.SelectAll()
                               End Sub
        End Sub

        ''' <summary>Show modally and return the text, or Nothing when cancelled.</summary>
        Public Shared Function Ask(owner As Window, title As String, label As String,
                                   initial As String, Optional okText As String = "确定",
                                   Optional hint As String = "") As String
            Dim dlg As New PromptDialog(title, label, initial, okText, hint)
            If owner IsNot Nothing Then dlg.Owner = owner
            Dim result = dlg.ShowDialog()
            If result = True Then Return dlg.Value
            Return Nothing
        End Function

    End Class

End Namespace
