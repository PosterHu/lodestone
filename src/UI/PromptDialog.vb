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
            Background = New SolidColorBrush(Color.FromRgb(&H1B, &H1D, &H21))
            Foreground = New SolidColorBrush(Color.FromRgb(&HE6, &HE8, &HEB))
            ShowInTaskbar = False

            Dim root As New StackPanel With {.Margin = New Thickness(18, 16, 18, 14)}

            root.Children.Add(New TextBlock With {
                .Text = label,
                .FontSize = 12,
                .Foreground = New SolidColorBrush(Color.FromRgb(&H8A, &H90, &H99)),
                .Margin = New Thickness(0, 0, 0, 6)
            })

            _box = New TextBox With {
                .Text = If(initial, ""),
                .FontSize = 14,
                .Padding = New Thickness(8, 6, 8, 6),
                .Background = New SolidColorBrush(Color.FromRgb(&H21, &H24, &H29)),
                .Foreground = New SolidColorBrush(Color.FromRgb(&HF0, &HF2, &HF4)),
                .BorderBrush = New SolidColorBrush(Color.FromRgb(&H31, &H36, &H3E)),
                .BorderThickness = New Thickness(1),
                .CaretBrush = New SolidColorBrush(Color.FromRgb(&HE6, &HE8, &HEB))
            }
            root.Children.Add(_box)

            If Not String.IsNullOrEmpty(hint) Then
                root.Children.Add(New TextBlock With {
                    .Text = hint,
                    .FontSize = 11,
                    .TextWrapping = TextWrapping.Wrap,
                    .Foreground = New SolidColorBrush(Color.FromRgb(&H5F, &H66, &H6F)),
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

            Content = root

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
