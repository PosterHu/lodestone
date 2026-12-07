Imports System
Imports System.Globalization
Imports System.Windows.Data

Namespace Lodestone.UI

    ''' <summary>
    ''' Compact download counts (1.2M / 340K / 812) for the Modrinth cards.
    ''' <para>
    ''' This lives in the UI layer on purpose: the core ModSearchHit keeps the raw
    ''' integer so tests and sorting still see the real number.
    ''' </para>
    ''' </summary>
    Public Class DownloadsTextConverter
        Implements IValueConverter

        Public Function Convert(value As Object, targetType As Type,
                                parameter As Object, culture As CultureInfo) As Object Implements IValueConverter.Convert
            Dim n As Long
            Try
                n = System.Convert.ToInt64(value, CultureInfo.InvariantCulture)
            Catch
                Return "—"
            End Try
            If n >= 1000000L Then Return (n / 1000000.0).ToString("0.#", CultureInfo.InvariantCulture) & "M"
            If n >= 1000L Then Return (n / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) & "K"
            Return n.ToString(CultureInfo.InvariantCulture)
        End Function

        Public Function ConvertBack(value As Object, targetType As Type,
                                    parameter As Object, culture As CultureInfo) As Object Implements IValueConverter.ConvertBack
            Return Binding.DoNothing
        End Function

    End Class

End Namespace
