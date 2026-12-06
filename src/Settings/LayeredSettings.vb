Imports System
Imports System.Collections.Generic

Namespace Settings

    ''' <summary>
    ''' Backing store abstraction. A registry-backed store stays possible while
    ''' JSON file stores are allowed per instance.
    ''' </summary>
    Public Interface ISettingStore
        Function Read(key As String) As Object
        Sub Write(key As String, value As Object)
        Sub Remove(key As String)
        Function Contains(key As String) As Boolean
        Function Keys() As IEnumerable(Of String)
        Sub Flush()
    End Interface

    ''' <summary>
    ''' In-memory store, also usable as a fallback and in tests.
    ''' </summary>
    Public Class MemorySettingStore
        Implements ISettingStore

        Private ReadOnly _data As New Dictionary(Of String, Object)(StringComparer.OrdinalIgnoreCase)

        Public Function Read(key As String) As Object Implements ISettingStore.Read
            Dim v As Object = Nothing
            If _data.TryGetValue(key, v) Then Return v
            Return Nothing
        End Function

        Public Sub Write(key As String, value As Object) Implements ISettingStore.Write
            If value Is Nothing Then
                _data.Remove(key)
            Else
                _data(key) = value
            End If
        End Sub

        Public Sub Remove(key As String) Implements ISettingStore.Remove
            _data.Remove(key)
        End Sub

        Public Function Contains(key As String) As Boolean Implements ISettingStore.Contains
            Return _data.ContainsKey(key)
        End Function

        Public Function Keys() As IEnumerable(Of String) Implements ISettingStore.Keys
            Return New List(Of String)(_data.Keys)
        End Function

        Public Sub Flush() Implements ISettingStore.Flush
        End Sub

        Public Function Snapshot() As Dictionary(Of String, Object)
            Return New Dictionary(Of String, Object)(_data, StringComparer.OrdinalIgnoreCase)
        End Function

        Public Sub LoadFrom(source As IDictionary(Of String, Object))
            _data.Clear()
            If source Is Nothing Then Return
            For Each kv In source
                _data(kv.Key) = kv.Value
            Next
        End Sub

    End Class

    ''' <summary>
    ''' Resolution result for one key: where the value came from.
    ''' </summary>
    Public Structure ResolvedSetting
        Public Key As String
        Public Value As Object
        Public Source As SettingScope
        Public IsExplicit As Boolean
    End Structure

    ''' <summary>
    ''' Layered settings: global defaults -> profile preset -> instance override.
    ''' Flat keys, inherited resolution, explicit per-instance overrides with
    ''' "reset to inherited" semantics.
    ''' </summary>
    Public Class LayeredSettings

        Private ReadOnly _registry As SettingRegistry
        Private ReadOnly _global As ISettingStore
        Private ReadOnly _instance As ISettingStore
        Private ReadOnly _overrideKeys As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Private ReadOnly _preset As Dictionary(Of String, Object)
        Private ReadOnly _gate As New Object()

        Public Sub New(registry As SettingRegistry, globalStore As ISettingStore, instanceStore As ISettingStore)
            If registry Is Nothing Then Throw New ArgumentNullException(NameOf(registry))
            _registry = registry
            _global = If(globalStore, New MemorySettingStore())
            _instance = If(instanceStore, New MemorySettingStore())
            _preset = Nothing
        End Sub

        Public Sub New(registry As SettingRegistry, globalStore As ISettingStore, instanceStore As ISettingStore, preset As IDictionary(Of String, Object))
            Me.New(registry, globalStore, instanceStore)
            If preset IsNot Nothing Then
                _preset = New Dictionary(Of String, Object)(StringComparer.OrdinalIgnoreCase)
                For Each kv In preset
                    _preset(kv.Key) = kv.Value
                Next
            End If
        End Sub

        ''' <summary>Instance store backing this layer set.</summary>
        Public ReadOnly Property InstanceStore As ISettingStore
            Get
                Return _instance
            End Get
        End Property

        Public ReadOnly Property GlobalStore As ISettingStore
            Get
                Return _global
            End Get
        End Property

        ''' <summary>
        ''' Resolve one key through the chain. Instance wins, then preset,
        ''' then global, then the registry default.
        ''' </summary>
        Public Function Resolve(key As String) As ResolvedSetting
            Dim def = _registry.Require(key)
            Dim r As New ResolvedSetting With {.Key = key}

            If def.Scope <> SettingScope.GlobalOnly Then
                SyncLock _gate
                    If _overrideKeys.Contains(key) Then
                        Dim v = _instance.Read(key)
                        If v IsNot Nothing Then
                            r.Value = def.Coerce(v)
                            r.Source = SettingScope.InstanceOnly
                            r.IsExplicit = True
                            Return r
                        End If
                    End If
                End SyncLock

                If _preset IsNot Nothing Then
                    Dim pv As Object = Nothing
                    If _preset.TryGetValue(key, pv) AndAlso pv IsNot Nothing Then
                        r.Value = def.Coerce(pv)
                        r.Source = SettingScope.Inherit
                        r.IsExplicit = True
                        Return r
                    End If
                End If
            End If

            Dim gv = _global.Read(key)
            If gv IsNot Nothing Then
                r.Value = def.Coerce(gv)
                r.Source = SettingScope.GlobalOnly
                Return r
            End If

            r.Value = def.DefaultValue
            r.Source = SettingScope.GlobalOnly
            Return r
        End Function

        Public Function [Get](Of T)(key As String) As T
            Dim r = Resolve(key)
            If r.Value Is Nothing Then Return Nothing
            Return CType(Convert.ChangeType(r.Value, GetType(T)), T)
        End Function

        ''' <summary>
        ''' Write at the instance layer. Only allowed for keys whose scope
        ''' permits an instance override.
        ''' </summary>
        Public Sub SetInstanceValue(key As String, value As Object)
            Dim def = _registry.Require(key)
            If def.Scope = SettingScope.GlobalOnly Then
                Throw New InvalidOperationException("Setting '" & key & "' is global-only and cannot be overridden per instance.")
            End If
            SyncLock _gate
                _instance.Write(key, value)
                _overrideKeys.Add(key)
            End SyncLock
        End Sub

        Public Sub SetGlobalValue(key As String, value As Object)
            Dim def = _registry.Require(key)
            _global.Write(key, def.Coerce(value))
        End Sub

        ''' <summary>Drop the instance override so the key inherits again.</summary>
        Public Sub ClearInstanceValue(key As String)
            SyncLock _gate
                _instance.Remove(key)
                _overrideKeys.Remove(key)
            End SyncLock
        End Sub

        Public Function IsOverridden(key As String) As Boolean
            SyncLock _gate
                Return _overrideKeys.Contains(key)
            End SyncLock
        End Function

        ''' <summary>Keys explicitly overridden at instance level.</summary>
        Public Function OverriddenKeys() As List(Of String)
            SyncLock _gate
                Return New List(Of String)(_overrideKeys)
            End SyncLock
        End Function

        ''' <summary>
        ''' Materialize every registered key into the instance store.
        ''' Used when exporting an instance so it becomes self-contained
        ''' (HMCL does this when exporting a modpack).
        ''' </summary>
        Public Sub FlattenToInstance()
            For Each key In _registry.Keys
                Dim r = Resolve(key)
                _instance.Write(key, r.Value)
                SyncLock _gate
                    _overrideKeys.Add(key)
                End SyncLock
            Next
        End Sub

        ''' <summary>Copy resolved values into a plain dictionary (for export/presets).</summary>
        Public Function Export(onlyOverridden As Boolean) As Dictionary(Of String, Object)
            Dim result As New Dictionary(Of String, Object)(StringComparer.OrdinalIgnoreCase)
            For Each key In _registry.Keys
                If onlyOverridden AndAlso Not IsOverridden(key) Then Continue For
                result(key) = Resolve(key).Value
            Next
            Return result
        End Function

    End Class

End Namespace
