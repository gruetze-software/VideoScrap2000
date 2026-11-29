using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using VideoScrap2000.ViewModels;

namespace VideoScrap2000.Views;

public sealed class ActorReorder : AvaloniaObject
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<ActorReorder, ListBox, bool>("IsEnabled");
    public static bool GetIsEnabled(ListBox list) => list.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(ListBox list, bool value) => list.SetValue(IsEnabledProperty, value);
    private static readonly DataFormat<DragActors> Format = DataFormat.CreateInProcessFormat<DragActors>("VideoScrap2000.CastOrder");
    private sealed record DragActors(ListBox Source, ActorEditor[] Actors);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ListBox, State> States = new();
    private sealed class State
    {
        public PointerPressedEventArgs? Press;
        public Point Start;
        public ActorEditor? Actor;
        public ActorEditor[] Selected = [];
        public ListBoxItem? Marker;
        public bool Dragging;
    }

    static ActorReorder()
    {
        IsEnabledProperty.Changed.AddClassHandler<ListBox>((list, change) =>
        {
            if (change.GetNewValue<bool>())
            {
                list.AddHandler(InputElement.PointerPressedEvent, Pressed, RoutingStrategies.Tunnel, true);
                list.PointerMoved += Moved;
                list.PointerReleased += Released;
                DragDrop.SetAllowDrop(list, true);
                list.AddHandler(DragDrop.DragOverEvent, Over);
                list.AddHandler(DragDrop.DragLeaveEvent, Leave);
                list.AddHandler(DragDrop.DropEvent, Drop);
            }
            else
            {
                list.RemoveHandler(InputElement.PointerPressedEvent, Pressed);
                list.PointerMoved -= Moved;
                list.PointerReleased -= Released;
                list.RemoveHandler(DragDrop.DragOverEvent, Over);
                list.RemoveHandler(DragDrop.DragLeaveEvent, Leave);
                list.RemoveHandler(DragDrop.DropEvent, Drop);
                DragDrop.SetAllowDrop(list, false);
                ClearMarker(list);
                if (States.TryGetValue(list, out var state)) { state.Press = null; state.Actor = null; state.Selected = []; }
            }
        });
    }

    private static bool CanMove(ListBox list) => GetIsEnabled(list) && list.IsEffectivelyEnabled
        && TopLevel.GetTopLevel(list)?.DataContext is not MainViewModel { IsBusy: true };
    private static ListBoxItem? Row(ListBox list, object? source)
    {
        if (source is not Control control) return null;
        var row = control as ListBoxItem ?? control.GetVisualAncestors().OfType<ListBoxItem>().FirstOrDefault();
        return row?.DataContext is ActorEditor actor && ReferenceEquals(list.ContainerFromItem(actor), row) ? row : null;
    }

    private static void Pressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not ListBox list || !CanMove(list) || !e.GetCurrentPoint(list).Properties.IsLeftButtonPressed
            || e.Source is not Control control || control is Button || control.GetVisualAncestors().OfType<Button>().Any()) return;
        var state = States.GetOrCreateValue(list);
        state.Press = e; state.Start = e.GetPosition(list); state.Actor = Row(list, e.Source)?.DataContext as ActorEditor;
        state.Selected = list.SelectedItems?.OfType<ActorEditor>().ToArray() ?? [];
    }
    private static void Released(object? sender, PointerReleasedEventArgs e)
    {
        if (sender is ListBox list && States.TryGetValue(list, out var state) && !state.Dragging)
        { state.Press = null; state.Actor = null; state.Selected = []; }
    }
    private static async void Moved(object? sender, PointerEventArgs e)
    {
        if (sender is not ListBox list || !CanMove(list) || !States.TryGetValue(list, out var state)
            || state.Dragging || state.Press is not { } press || state.Actor is not { } actor
            || !e.GetCurrentPoint(list).Properties.IsLeftButtonPressed) return;
        var delta = e.GetPosition(list) - state.Start;
        if (Math.Abs(delta.X) < 5 && Math.Abs(delta.Y) < 5) return;
        var selected = state.Selected.Contains(actor) ? state.Selected : list.SelectedItems?.OfType<ActorEditor>().ToArray() ?? [];
        if (!selected.Contains(actor)) selected = [actor];
        state.Dragging = true;
        try
        {
            e.Pointer.Capture(null);
            var data = new DataTransfer();
            data.Add(DataTransferItem.Create(Format, new DragActors(list, selected)));
            await DragDrop.DoDragDropAsync(press, data, DragDropEffects.Move);
        }
        finally
        {
            state.Dragging = false; state.Press = null; state.Actor = null; state.Selected = []; ClearMarker(list);
            ListSelection.FocusSelectedItem(list);
        }
    }

    private static void ClearMarker(ListBox list)
    {
        if (!States.TryGetValue(list, out var state) || state.Marker is not { } marker) return;
        marker.Classes.Remove("actorDropBefore"); marker.Classes.Remove("actorDropAfter"); state.Marker = null;
    }
    private static void Leave(object? sender, DragEventArgs e) { if (sender is ListBox list) ClearMarker(list); }
    private static void Over(object? sender, DragEventArgs e)
    {
        if (sender is not ListBox list) return;
        ClearMarker(list);
        e.DragEffects = DragDropEffects.None;
        if (!CanMove(list) || e.DataTransfer.TryGetValue(Format) is not { } data || !ReferenceEquals(list, data.Source)) return;
        e.DragEffects = DragDropEffects.Move; e.Handled = true;
        if (Row(list, e.Source) is { } row)
        {
            row.Classes.Add(e.GetPosition(row).Y < row.Bounds.Height / 2 ? "actorDropBefore" : "actorDropAfter");
            States.GetOrCreateValue(list).Marker = row;
        }
        if (list.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is { } scroll)
        {
            var y = e.GetPosition(list).Y;
            if (y < 24 || y > list.Bounds.Height - 24)
                scroll.Offset = new Vector(scroll.Offset.X, Math.Clamp(scroll.Offset.Y + (y < 24 ? -18 : 18), 0, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height)));
        }
    }
    private static void Drop(object? sender, DragEventArgs e)
    {
        if (sender is not ListBox list) return;
        ClearMarker(list);
        if (!CanMove(list) || e.DataTransfer.TryGetValue(Format) is not { } data || !ReferenceEquals(list, data.Source)
            || list.ItemsSource is not ObservableCollection<ActorEditor> actors || !data.Actors.All(actors.Contains)) return;
        var target = actors.Count;
        if (Row(list, e.Source) is { DataContext: ActorEditor actor } row)
            target = actors.IndexOf(actor) + (e.GetPosition(row).Y >= row.Bounds.Height / 2 ? 1 : 0);
        Move(actors, data.Actors, target);
        list.SelectedItems?.Clear();
        foreach (var selected in data.Actors) list.SelectedItems?.Add(selected);
        list.ScrollIntoView(data.Actors[0]);
        e.DragEffects = DragDropEffects.Move; e.Handled = true;
    }

    internal static void Move(ObservableCollection<ActorEditor> actors, IReadOnlyCollection<ActorEditor> selected, int insertionIndex)
    {
        var before = actors.ToArray();
        var moving = before.Where(selected.Contains).ToArray();
        if (moving.Length == 0) return;
        insertionIndex = Math.Clamp(insertionIndex, 0, before.Length);
        var target = insertionIndex - before.Take(insertionIndex).Count(selected.Contains);
        var order = before.Where(actor => !selected.Contains(actor)).ToList();
        order.InsertRange(target, moving);
        for (var i = 0; i < order.Count; i++)
        {
            var old = actors.IndexOf(order[i]);
            if (old != i) actors.Move(old, i);
            actors[i].Order = i;
        }
    }
}
