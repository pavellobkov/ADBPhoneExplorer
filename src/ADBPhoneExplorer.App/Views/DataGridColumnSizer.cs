using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Avalonia.Threading;

namespace ADBPhoneExplorer.App.Views;

/// <summary>
/// Maintains proportional <see cref="DataGrid"/> column widths via explicit pixels
/// and recomputes them when the table is resized.
/// </summary>
/// <remarks>
/// Why this is needed. DataGrid "star" columns (<c>Width="1.9*"</c>) under frequent resizes
/// of the window lead to an unbreakable layout cycle: Avalonia starts laying out the rows again
/// (in the log — "Layout cycle detected … DataGridRowsPresenter was enqueued '10' times"),
/// the UI thread burns out recomputing thousands of rows, the interface stops responding, and only
/// a restart helps. The widths are already given in pixels in XAML.
/// The column weight is used for the deferred recomputation.
/// </remarks>
public sealed class DataGridColumnSizer : AvaloniaObject
{
    public static readonly AttachedProperty<double> WeightProperty =
        AvaloniaProperty.RegisterAttached<DataGridColumnSizer, DataGridColumn, double>("Weight");

    public static double GetWeight(DataGridColumn column) => column.GetValue(WeightProperty);

    public static void SetWeight(DataGridColumn column, double weight) => column.SetValue(WeightProperty, weight);

    /// <summary>Minimum width of a proportional column, in pixels.</summary>
    private const double MinColumnWidth = 48;

    /// <summary>Width of the vertical scroll bar if the theme did not report it.</summary>
    private const double FallbackScrollBarWidth = 18;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DataGrid, Sizer> Sizers = new();

    /// <summary>Enables proportion recomputation for the table (idempotent).</summary>
    public static void Attach(DataGrid? grid)
    {
        if (grid is null)
        {
            return;
        }

        _ = Sizers.GetValue(grid, static g => new Sizer(g));
    }

    /// <summary>Enables recomputation for all tables in the visual tree.</summary>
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

            // We live exactly as long as the table: the event subscription does not leak.
            grid.PropertyChanged += (_, changed) =>
            {
                // The size changed or the table was shown (section switch) — recompute.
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

        /// <summary>Captures the column proportions given by weights in XAML.</summary>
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
