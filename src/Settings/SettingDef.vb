Imports System
Imports System.Collections.Generic

Namespace Settings

    Public Enum SettingScope
        GlobalOnly = 0
        InstanceOnly = 1
        Inherit = 2
    End Enum

    Public Enum SettingValueType
        Text = 0
        Whole = 1
        Flag = 2
        Fractional = 3
        Json = 4
    End Enum

    ''' <summary>
    ''' Declarative metadata for one setting key.
    ''' Flat keys plus scope, category and type, so the UI can be generated.
    ''' </summary>
    Public NotInheritable Class SettingDef

        Public ReadOnly Property Key As String
        Public ReadOnly Property Scope As SettingScope
        Public ReadOnly Property ValueType As SettingValueType
        Public ReadOnly Property Category As String
        Public ReadOnly Property Encrypted As Boolean
        Public ReadOnly Property DefaultValue As Object
        Public ReadOnly Property Description As String

        Public Sub New(key As String,
                       defaultValue As Object,
                       scope As SettingScope,
                       valueType As SettingValueType,
                       category As String,
                       Optional encrypted As Boolean = False,
                       Optional description As String = "")
            Me.Key = key
            Me.DefaultValue = defaultValue
            Me.Scope = scope
            Me.ValueType = valueType
            Me.Category = category
            Me.Encrypted = encrypted
            Me.Description = description
        End Sub

        Public Function Coerce(value As Object) As Object
            If value Is Nothing Then Return DefaultValue
            Select Case ValueType
                Case SettingValueType.Flag
                    Return Convert.ToBoolean(value)
                Case SettingValueType.Whole
                    Return Convert.ToInt32(value)
                Case SettingValueType.Fractional
                    Return Convert.ToDouble(value)
                Case Else
                    Return Convert.ToString(value)
            End Select
        End Function

    End Class

    ''' <summary>
    ''' Registry of known settings. Lookup only, holds no user values.
    ''' </summary>
    Public Class SettingRegistry

        Private ReadOnly _defs As Dictionary(Of String, SettingDef)

        Public Sub New()
            _defs = New Dictionary(Of String, SettingDef)(StringComparer.OrdinalIgnoreCase)
        End Sub

        Public Sub Register(def As SettingDef)
            If def Is Nothing Then Throw New ArgumentNullException(NameOf(def))
            If String.IsNullOrWhiteSpace(def.Key) Then Throw New ArgumentException("Setting key required.", NameOf(def))
            _defs(def.Key) = def
        End Sub

        Public Sub RegisterRange(defs As IEnumerable(Of SettingDef))
            If defs Is Nothing Then Return
            For Each d In defs
                Register(d)
            Next
        End Sub

        Public Function TryGet(key As String) As SettingDef
            If String.IsNullOrEmpty(key) Then Return Nothing
            Dim found As SettingDef = Nothing
            If _defs.TryGetValue(key, found) Then Return found
            Return Nothing
        End Function

        Public Function Require(key As String) As SettingDef
            Dim d = TryGet(key)
            If d Is Nothing Then Throw New KeyNotFoundException("Unknown setting: " & key)
            Return d
        End Function

        Public Function ByCategory(category As String) As List(Of SettingDef)
            Dim result As New List(Of SettingDef)
            For Each d In _defs.Values
                If String.Equals(d.Category, category, StringComparison.OrdinalIgnoreCase) Then result.Add(d)
            Next
            result.Sort(Function(a, b) String.CompareOrdinal(a.Key, b.Key))
            Return result
        End Function

        Public ReadOnly Property Count As Integer
            Get
                Return _defs.Count
            End Get
        End Property

        Public ReadOnly Property Keys As IEnumerable(Of String)
            Get
                Return _defs.Keys
            End Get
        End Property

    End Class

End Namespace
