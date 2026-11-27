using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Avalonia.Threading;

namespace ADBPhoneExplorer.App.Views;

/// <summary>
/// Поддерживает пропорциональные ширины колонок <see cref="DataGrid"/> через явные пиксели
/// и пересчитывает их при изменении размера таблицы.
/// </summary>
/// <remarks>
/// Зачем это нужно. «Звёздные» колонки DataGrid (<c>Width="1.9*"</c>) при частых ресайзах
/// окна приводят к неустранимому циклу компоновки: Avalonia начинает заново размещать строки
/// (в журнале — «Layout cycle detected … DataGridRowsPresenter was enqueued '10' times»),
/// UI-поток выгорает на пересчёте тысячи строк, интерфейс перестаёт отвечать, и помогает
/// только перезагрузка. Ширины заданы в пикселях уже в XAML.
/// Вес колонки используется при отложенном пересчёте.
/// </remarks>
public sealed class DataGridColumnSizer : AvaloniaObject
{
    public static readonly AttachedProperty<double> WeightProperty =
        AvaloniaProperty.RegisterAttached<DataGridColumnSizer, DataGridColumn, double>("Weight");

    public static double GetWeight(DataGridColumn column) => column.GetValue(WeightProperty);

    public static void SetWeight(DataGridColumn column, double weight) => column.SetValue(WeightProperty, weight);

    /// <summary>Минимальная ширина пропорциональной колонки, пиксели.</summary>
    private const double MinColumnWidth = 48;

    /// <summary>Ширина вертикальной полосы прокрутки, если тема её не сообщила.</summary>
    private const double FallbackScrollBarWidth = 18;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DataGrid, Sizer> Sizers = new();

    /// <summary>Подключает пересчёт пропорций для таблицы (идемпотентно).</summary>
    public static void Attach(DataGrid? grid)
    {
        if (grid is null)
        {
            return;
        }

        _ = Sizers.GetValue(grid, static g => new Sizer(g));
    }

    /// <summary>Подключает пересчёт для всех таблиц в визуальном дереве.</summary>
    public static void AttachAll(Visual root)
    {
        foreach (var grid in root.GetVisualDescendants().OfType<DataGrid>())
        {
            Attach(grid);
        }
    }

    private sealed class Sizer
    {
        private readonly DataGrid _grid;

        private DataGridColumn[]? _proportionalColumns;
        private double[] _weights = Array.Empty<double>();
        private double _fixedWidth;
        private bool _applyPending;

        public Sizer(DataGrid grid)
        {
            _grid = grid;

            // Живём ровно столько, сколько таблица: подписка на событие не утекает.
            grid.PropertyChanged += (_, changed) =>
            {
                // Размер изменился или таблицу показали (переключение раздела) — пересчитываем.
                if (changed.Property == Layoutable.BoundsProperty ||
                    changed.Property == Layoutable.IsVisibleProperty)
                {
                    ScheduleApply();
                }
            };
            ScheduleApply();
        }

        private void ScheduleApply()
        {
            if (_applyPending)
            {
                return;
            }

            _applyPending = true;
            Dispatcher.UIThread.Post(() =>
            {
                _applyPending = false;
                Apply();
            }, DispatcherPriority.Background);
        }

        private void Apply()
        {
            var width = _grid.Bounds.Width;
            if (width <= 0)
            {
                return;
            }

            CaptureProportions();

            if (_proportionalColumns is null || _proportionalColumns.Length == 0)
            {
                return;
            }

            var available = width - VerticalScrollBarWidth();
            var flexible = available - _fixedWidth;
            if (flexible <= 0)
            {
                return;
            }

            var totalWeight = _weights.Sum();
            if (totalWeight <= 0)
            {
                return;
            }

            var scale = flexible / totalWeight;
            for (var i = 0; i < _proportionalColumns.Length; i++)
            {
                var column = _proportionalColumns[i];
                if (!column.IsVisible)
                {
                    continue;
                }

                var pixels = Math.Max(MinColumnWidth, Math.Floor(_weights[i] * scale));
                if (column.Width.IsAbsolute && Math.Abs(column.Width.Value - pixels) < 0.5)
                {
                    continue;
                }

                column.Width = new DataGridLength(pixels);
            }
        }

        /// <summary>Фиксирует пропорции колонок, заданные весами в XAML.</summary>
        private void CaptureProportions()
        {
            if (_proportionalColumns is not null)
            {
                return;
            }

            var proportional = new List<DataGridColumn>();
            var weights = new List<double>();
            var fixedWidth = 0d;

            foreach (var column in _grid.Columns)
            {
                if (!column.IsVisible)
                {
                    continue;
                }

                var weight = GetWeight(column);
                if (weight > 0)
                {
                    proportional.Add(column);
                    weights.Add(weight);
                }
                else if (!double.IsNaN(column.Width.Value))
                {
                    fixedWidth += column.Width.Value;
                }
            }

            _proportionalColumns = proportional.ToArray();
            _weights = weights.ToArray();
            _fixedWidth = fixedWidth;
        }

        private double VerticalScrollBarWidth()
        {
            var scrollBar = _grid.GetVisualDescendants()
                .OfType<ScrollBar>()
                .FirstOrDefault(bar => bar.Name == "PART_VerticalScrollbar");

            if (scrollBar is { IsVisible: true })
            {
                return scrollBar.Width > 0 ? scrollBar.Width : FallbackScrollBarWidth;
            }

            return 0;
        }
    }
}
