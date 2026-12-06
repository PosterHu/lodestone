Imports System
Imports System.Collections.Generic

Namespace Core

    ''' <summary>
    ''' Minimal service locator. Keeps module dependencies explicit without a DI container.
    ''' HMCL wires services through static objects; this makes the wiring testable.
    ''' </summary>
    Public NotInheritable Class ServiceHub

        Private Sub New()
        End Sub

        Private Shared ReadOnly _instance As New ServiceHub()
        Private ReadOnly _map As New Dictionary(Of Type, Object)

        Public Shared ReadOnly Property Current As ServiceHub
            Get
                Return _instance
            End Get
        End Property

        Public Sub Register(Of T)(impl As T)
            If impl Is Nothing Then Throw New ArgumentNullException(NameOf(impl))
            SyncLock _map
                _map(GetType(T)) = impl
            End SyncLock
        End Sub

        Public Sub RegisterInstance(t As Type, impl As Object)
            If t Is Nothing Then Throw New ArgumentNullException(NameOf(t))
            If impl Is Nothing Then Throw New ArgumentNullException(NameOf(impl))
            SyncLock _map
                _map(t) = impl
            End SyncLock
        End Sub

        Public Function GetService(Of T)() As T
            Dim svc As T = Nothing
            If TryGetService(svc) Then Return svc
            Throw New KeyNotFoundException("Service not registered: " & GetType(T).FullName)
        End Function

        Public Function TryGetService(Of T)(ByRef service As T) As Boolean
            SyncLock _map
                Dim raw As Object = Nothing
                If _map.TryGetValue(GetType(T), raw) AndAlso TypeOf raw Is T Then
                    service = DirectCast(raw, T)
                    Return True
                End If
            End SyncLock
            service = Nothing
            Return False
        End Function

        Public Sub Clear()
            SyncLock _map
                _map.Clear()
            End SyncLock
        End Sub

    End Class

    ''' <summary>
    ''' Typed publish/subscribe bus, used for cross-module notifications
    ''' (instance changed, download failed, account expired).
    ''' </summary>
    Public NotInheritable Class EventBus

        Private Sub New()
        End Sub

        Private Shared ReadOnly _instance As New EventBus()
        Private ReadOnly _handlers As New Dictionary(Of Type, List(Of Action(Of Object)))
        Private ReadOnly _gate As New Object()

        Public Shared ReadOnly Property Current As EventBus
            Get
                Return _instance
            End Get
        End Property

        Public Sub Subscribe(Of TEvent)(handler As Action(Of TEvent))
            If handler Is Nothing Then Throw New ArgumentNullException(NameOf(handler))
            Dim key = GetType(TEvent)
            SyncLock _gate
                Dim list As List(Of Action(Of Object)) = Nothing
                If Not _handlers.TryGetValue(key, list) Then
                    list = New List(Of Action(Of Object))()
                    _handlers(key) = list
                End If
                list.Add(Sub(o) handler(DirectCast(o, TEvent)))
            End SyncLock
        End Sub

        Public Sub Publish(Of TEvent)(payload As TEvent)
            Dim key = GetType(TEvent)
            Dim snapshot As Action(Of Object)()
            SyncLock _gate
                Dim list As List(Of Action(Of Object)) = Nothing
                If Not _handlers.TryGetValue(key, list) Then Return
                snapshot = list.ToArray()
            End SyncLock
            For Each h In snapshot
                Try
                    h(payload)
                Catch ex As Exception
                    ' A failing subscriber must not break the publisher.
                    Diagnostics.Debug.WriteLine("[EventBus] handler failed: " & ex.Message)
                End Try
            Next
        End Sub

        Public Sub Reset()
            SyncLock _gate
                _handlers.Clear()
            End SyncLock
        End Sub

    End Class

End Namespace
