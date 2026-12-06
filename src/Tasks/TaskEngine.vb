Imports System
Imports System.Collections.Generic
Imports System.Threading

Namespace Tasks

    Public Enum TaskState
        Waiting = 0
        Running = 1
        Succeeded = 2
        Failed = 3
        Canceled = 4
    End Enum

    Public Class TaskProgressEventArgs
        Inherits EventArgs

        Public ReadOnly Property OverallPercent As Double
        Public ReadOnly Property Message As String
        Public ReadOnly Property SubTaskName As String

        Public Sub New(overallPercent As Double, message As String, subTaskName As String)
            Me.OverallPercent = overallPercent
            Me.Message = message
            Me.SubTaskName = subTaskName
        End Sub

    End Class

    ''' <summary>
    ''' One unit of work. Every operation that can take time is a task with
    ''' progress, cancellation and sub-steps.
    ''' </summary>
    Public MustInherit Class GameTask

        Private _state As TaskState = TaskState.Waiting
        Private _percent As Double = 0
        Private _message As String = ""

        Public ReadOnly Property Name As String
        Public ReadOnly Property Cancellation As CancellationToken

        Public Event ProgressChanged As EventHandler(Of TaskProgressEventArgs)
        Public Event StateChanged As EventHandler

        Protected Sub New(name As String, cancellation As CancellationToken)
            Me.Name = If(name, Me.GetType().Name)
            Me.Cancellation = cancellation
        End Sub

        Public ReadOnly Property State As TaskState
            Get
                Return _state
            End Get
        End Property

        Public ReadOnly Property Percent As Double
            Get
                Return _percent
            End Get
        End Property

        Public ReadOnly Property Message As String
            Get
                Return _message
            End Get
        End Property

        Protected Sub Report(percent As Double, message As String)
            If percent < 0 Then percent = 0
            If percent > 100 Then percent = 100
            _percent = percent
            If message IsNot Nothing Then _message = message
            RaiseEvent ProgressChanged(Me, New TaskProgressEventArgs(_percent, _message, Me.Name))
        End Sub

        Protected Sub SetState(newState As TaskState)
            _state = newState
            RaiseEvent StateChanged(Me, EventArgs.Empty)
        End Sub

        ''' <summary>Implementation body. Throw to fail the task.</summary>
        Protected MustOverride Sub RunCore()

        Friend Sub Execute()
            If _state <> TaskState.Waiting Then
                Throw New InvalidOperationException("Task already executed: " & Name)
            End If
            SetState(TaskState.Running)
            Report(0, "开始")
            Try
                Cancellation.ThrowIfCancellationRequested()
                RunCore()
                If Cancellation.IsCancellationRequested Then
                    SetState(TaskState.Canceled)
                    Report(_percent, "已取消")
                Else
                    Report(100, "完成")
                    SetState(TaskState.Succeeded)
                End If
            Catch ex As OperationCanceledException
                Report(_percent, "已取消")
                SetState(TaskState.Canceled)
            Catch ex As Exception
                _message = ex.Message
                SetState(TaskState.Failed)
                RaiseEvent ProgressChanged(Me, New TaskProgressEventArgs(_percent, "失败：" & ex.Message, Me.Name))
                Throw
            End Try
        End Sub

    End Class

    ''' <summary>
    ''' Delegate-backed task, for inline steps.
    ''' </summary>
    Public Class ActionTask
        Inherits GameTask

        Private ReadOnly _body As Action(Of Action(Of Double, String))

        Public Sub New(name As String, cancellation As CancellationToken, body As Action(Of Action(Of Double, String)))
            MyBase.New(name, cancellation)
            If body Is Nothing Then Throw New ArgumentNullException(NameOf(body))
            _body = body
        End Sub

        Protected Overrides Sub RunCore()
            _body(Sub(p, m) Report(p, m))
        End Sub

    End Class

    ''' <summary>
    ''' Sequential task collection with weighted progress, nesting as
    ''' download -> install -> verify.
    ''' </summary>
    Public Class TaskSequence
        Inherits GameTask

        Private ReadOnly _steps As New List(Of Tuple(Of GameTask, Double))
        Private _totalWeight As Double = 0

        Public Sub New(name As String, cancellation As CancellationToken)
            MyBase.New(name, cancellation)
        End Sub

        ''' <summary>Append a step. Weight defaults to 1.0.</summary>
        Public Function Add(task As GameTask, Optional weight As Double = 1.0) As TaskSequence
            If task Is Nothing Then Throw New ArgumentNullException(NameOf(task))
            If weight <= 0 Then weight = 1.0
            _steps.Add(Tuple.Create(task, weight))
            _totalWeight += weight
            AddHandler task.ProgressChanged, AddressOf OnChildProgress
            Return Me
        End Function

        Public ReadOnly Property StepCount As Integer
            Get
                Return _steps.Count
            End Get
        End Property

        Private _doneWeight As Double = 0
        Private _currentWeight As Double = 0

        Private Sub OnChildProgress(sender As Object, e As TaskProgressEventArgs)
            Dim part = (_currentWeight * (e.OverallPercent / 100.0))
            Dim overall = ((_doneWeight + part) / If(_totalWeight = 0, 1, _totalWeight)) * 100.0
            Report(overall, e.Message)
        End Sub

        Protected Overrides Sub RunCore()
            For Each entry In _steps
                Cancellation.ThrowIfCancellationRequested()
                _currentWeight = entry.Item2
                entry.Item1.Execute()
                If entry.Item1.State <> TaskState.Succeeded Then
                    Throw New InvalidOperationException("子任务失败：" & entry.Item1.Name & " - " & entry.Item1.Message)
                End If
                _doneWeight += entry.Item2
            Next
        End Sub

    End Class

    ''' <summary>
    ''' Runs tasks on a background thread and marshals progress to a sink.
    ''' </summary>
    Public Class TaskRunner

        Public Event ProgressChanged As EventHandler(Of TaskProgressEventArgs)

        Private _current As GameTask

        Public ReadOnly Property IsBusy As Boolean
            Get
                Return _current IsNot Nothing AndAlso
                       (_current.State = TaskState.Running OrElse _current.State = TaskState.Waiting)
            End Get
        End Property

        ''' <summary>Run on a thread pool thread and block until finished.</summary>
        Public Function RunBlocking(task As GameTask, Optional timeoutMs As Integer = Timeout.Infinite) As TaskState
            If task Is Nothing Then Throw New ArgumentNullException(NameOf(task))
            _current = task
            AddHandler task.ProgressChanged, AddressOf OnProgress
            Try
                Dim worker = Threading.Tasks.Task.Run(Sub()
                                                          Try
                                                              task.Execute()
                                                          Catch
                                                              ' state already recorded on the task
                                                          End Try
                                                      End Sub)
                If Not worker.Wait(timeoutMs) Then
                    Return TaskState.Running
                End If
                Return task.State
            Finally
                RemoveHandler task.ProgressChanged, AddressOf OnProgress
                _current = Nothing
            End Try
        End Function

        Private Sub OnProgress(sender As Object, e As TaskProgressEventArgs)
            RaiseEvent ProgressChanged(Me, e)
        End Sub

    End Class

End Namespace
