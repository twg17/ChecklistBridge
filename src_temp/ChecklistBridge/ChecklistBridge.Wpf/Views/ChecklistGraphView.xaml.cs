using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using ChecklistBridge.Core.Models;
using ChecklistBridge.Core.Services;
using ChecklistBridge.Wpf.ViewModels;
using Microsoft.Win32;

namespace ChecklistBridge.Wpf.Views;

public partial class ChecklistGraphView : UserControl
{
    private class NodeLayout
    {
        public double Left;
        public double Top;
        public double Width;
        public double Height;
        public ChecklistItem Item = null!;
        public string Shape = "";

        public double CenterX => Left + Width / 2.0;
        public double CenterY => Top + Height / 2.0;
        public double Bottom => Top + Height;
    }

    private const double WStart = 190.0;
    private const double HStart = 48.0;
    private const double WAction = 190.0;
    private const double HAction = 62.0;
    private const double WCond = 210.0;
    private const double HCond = 54.0;
    private const double WFinish = 190.0;
    private const double HFinish = 48.0;

    private static readonly Color LineColor = Color.FromRgb(51, 65, 85);
    private static readonly Color YesColor = Color.FromRgb(21, 128, 61);
    private static readonly Color NoColor = Color.FromRgb(185, 28, 28);
    private static readonly Color SelectedBorderColor = Color.FromRgb(37, 99, 235);

    // Состояние выбора, мультивыделения и перетаскивания (Drag-and-Drop)
    private ChecklistItem? _selectedItem;
    private readonly List<ChecklistItem> _selectedItems = new();
    private List<ChecklistItem> _clipboardBlocks = new();
    private bool _isDragging;
    private ChecklistItem? _draggedItem;
    private Point _dragStartMouse;
    private readonly Dictionary<ChecklistItem, (double X, double Y)> _dragInitialPositions = new();
    private bool _suppressSidePanelEvents;

    // Выделение областью (Ctrl + ЛКМ) и перемещение по схеме (ПКМ)
    private bool _isRightMarqueePending;
    private bool _isDrawingMarquee;
    private Point _marqueeStartPoint;
    private Rectangle? _marqueeRect;
    private List<ChecklistItem> _marqueeBaseSelection = new();
    private bool _isPanning;
    private bool _panMoved;
    private Point _panStartScreen;
    private Point _panStartOffset;

    // История изменений для отката назад и вперед (Undo / Redo)
    private readonly Stack<List<ChecklistItem>> _undoStack = new();
    private readonly Stack<List<ChecklistItem>> _redoStack = new();
    private List<ChecklistItem>? _preDragSnapshot;

    // Состояние визуального соединения портов (Drag-to-Connect) и контекстного меню
    private Dictionary<int, NodeLayout> _currentLayouts = new();
    private bool _isConnectingPort;
    private ChecklistItem? _connectFromItem;
    private string _connectPortType = "next";
    private Point _connectStartPoint;
    private Line? _tempConnectLine;
    private Rectangle? _dropHighlightRect;
    private ChecklistItem? _hoveredTargetItem;
    private Point _lastCanvasMenuPoint = new(220, 40);

    public ChecklistGraphView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += (s, e) => { Redraw(); UpdateUndoRedoButtons(); };
        SizeChanged += (s, e) => Redraw(keepSelection: true);
    }

    private void SetSelection(IEnumerable<ChecklistItem> items)
    {
        _selectedItems.Clear();
        foreach (var it in items)
        {
            if (!_selectedItems.Contains(it)) _selectedItems.Add(it);
        }
        _selectedItem = _selectedItems.Count == 1 ? _selectedItems[0] : null;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        SetSelection(Array.Empty<ChecklistItem>());
        _undoStack.Clear();
        _redoStack.Clear();
        UpdateUndoRedoButtons();
        UpdateSidePanel();
        Redraw();
    }

    private static List<ChecklistItem> CloneItems(IEnumerable<ChecklistItem> source)
    {
        var list = new List<ChecklistItem>();
        foreach (var item in source)
        {
            list.Add(new ChecklistItem
            {
                LineNumber = item.LineNumber,
                TaskDescription = item.TaskDescription,
                Role = item.Role,
                ShapeType = item.ShapeType,
                X = item.X,
                Y = item.Y,
                NextStep = item.NextStep,
                NextStep2 = item.NextStep2,
                NextStep3 = item.NextStep3,
                NextStep4 = item.NextStep4
            });
        }
        return list;
    }

    private void SaveStateForUndo(List<ChecklistItem>? explicitSnapshot = null)
    {
        var items = GetCurrentItems();
        if (items == null && explicitSnapshot == null) return;
        var snapshot = explicitSnapshot ?? CloneItems(items!);
        _undoStack.Push(snapshot);
        if (_undoStack.Count > 50)
        {
            var arr = _undoStack.ToArray();
            _undoStack.Clear();
            for (int i = 49; i >= 0; i--) _undoStack.Push(arr[i]);
        }
        _redoStack.Clear();
        UpdateUndoRedoButtons();
    }

    private void UpdateUndoRedoButtons()
    {
        if (UndoBtn != null) UndoBtn.IsEnabled = _undoStack.Count > 0;
        if (RedoBtn != null) RedoBtn.IsEnabled = _redoStack.Count > 0;
    }

    private void UndoBtn_Click(object sender, RoutedEventArgs e) => Undo();
    private void RedoBtn_Click(object sender, RoutedEventArgs e) => Redo();

    public void Undo()
    {
        var items = GetCurrentItems();
        if (items == null || _undoStack.Count == 0) return;

        _redoStack.Push(CloneItems(items));
        var previous = _undoStack.Pop();
        RestoreItems(items, previous);
        UpdateUndoRedoButtons();
        Redraw(keepSelection: true);
    }

    public void Redo()
    {
        var items = GetCurrentItems();
        if (items == null || _redoStack.Count == 0) return;

        _undoStack.Push(CloneItems(items));
        var next = _redoStack.Pop();
        RestoreItems(items, next);
        UpdateUndoRedoButtons();
        Redraw(keepSelection: true);
    }

    private void RestoreItems(ObservableCollection<ChecklistItem> target, List<ChecklistItem> source)
    {
        var selNums = _selectedItems.Select(x => x.LineNumber).ToHashSet();
        target.Clear();
        foreach (var item in source)
        {
            target.Add(new ChecklistItem
            {
                LineNumber = item.LineNumber,
                TaskDescription = item.TaskDescription,
                Role = item.Role,
                ShapeType = item.ShapeType,
                X = item.X,
                Y = item.Y,
                NextStep = item.NextStep,
                NextStep2 = item.NextStep2,
                NextStep3 = item.NextStep3,
                NextStep4 = item.NextStep4
            });
        }

        SetSelection(target.Where(it => selNums.Contains(it.LineNumber)));
        UpdateSidePanel();
    }

    private ObservableCollection<ChecklistItem>? GetCurrentItems()
    {
        if (DataContext is ChecklistTemplateViewModel vm)
        {
            return vm.Items;
        }
        return null;
    }

    private string GetCurrentTemplateTitle()
    {
        if (DataContext is ChecklistTemplateViewModel vm)
        {
            return vm.Description;
        }
        return "Регламент_1С";
    }

    public void Redraw(bool keepSelection = false)
    {
        if (GraphCanvas == null) return;
        GraphCanvas.Children.Clear();

        var items = GetCurrentItems();
        if (items == null || !items.Any())
        {
            _currentLayouts.Clear();
            var emptyLabel = new TextBlock
            {
                Text = "В схеме пока нет шагов. Нажмите ПКМ или дважды кликните по полю (либо используйте панель справа), чтобы добавить блоки.",
                FontSize = 13,
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                Margin = new Thickness(30)
            };
            GraphCanvas.Children.Add(emptyLabel);
            return;
        }

        var list = items.ToList();
        var layoutMap = new Dictionary<int, NodeLayout>();

        for (int i = 0; i < list.Count; i++)
        {
            var item = list[i];
            string shape = (item.ShapeType ?? "").ToLowerInvariant();
            double w = WAction, h = HAction;
            if (shape.Contains("start") || shape.Contains("старт"))
            {
                w = WStart; h = HStart;
            }
            else if (shape.Contains("finish") || shape.Contains("заверш") || shape.Contains("end"))
            {
                w = WFinish; h = HFinish;
            }
            else if (shape.Contains("cond") || shape.Contains("услов"))
            {
                w = WCond; h = HCond;
            }

            double x = (double)item.X;
            double y = (double)item.Y;
            if (x <= 0 && y <= 0)
            {
                x = 220;
                y = 40 + i * 110;
                item.X = (decimal)x;
                item.Y = (decimal)y;
            }

            layoutMap[item.LineNumber] = new NodeLayout
            {
                Left = x,
                Top = y,
                Width = w,
                Height = h,
                Item = item,
                Shape = shape
            };
        }

        // Обновляем размер холста с запасом для скроллинга
        _currentLayouts = layoutMap;
        double maxX = layoutMap.Values.Max(n => n.Left + n.Width) + 200;
        double maxY = layoutMap.Values.Max(n => n.Bottom) + 200;
        GraphCanvas.Width = Math.Max(2000, maxX);
        GraphCanvas.Height = Math.Max(2000, maxY);

        // 1. Отрисовка стрелок и линий переходов (Manhattan 90°)
        int noBranchOffsetIndex = 0;
        var incomingLeftMap = new Dictionary<int, int>();
        for (int j = 0; j < list.Count; j++)
        {
            var srcItem = list[j];
            if (!layoutMap.TryGetValue(srcItem.LineNumber, out var srcLayout)) continue;
            string shape = srcLayout.Shape;

            if (shape.Contains("finish") || shape.Contains("заверш") || shape.Contains("end"))
            {
                continue; // У финиша нет исходящих стрелок
            }

            // УСЛОВИЕ: ветки «Да» и «Нет»
            if (shape.Contains("cond") || shape.Contains("услов"))
            {
                // Ветка «Да» (выход с правого бокового острия шестиугольника по стандарту 1С)
                // Если указан 0, стрелка никуда не идет (ветка завершается)
                int yesTarget = (int)srcItem.NextStep;

                if (yesTarget > 0 && yesTarget != srcItem.LineNumber && layoutMap.TryGetValue(yesTarget, out var yesLayout))
                {
                    Point rightStart = new Point(srcLayout.Left + srcLayout.Width, srcLayout.CenterY);
                    AddLabel("Да", new Point(rightStart.X + 8, rightStart.Y - 14), YesColor);

                    if (yesLayout.CenterX >= srcLayout.Left + srcLayout.Width + 15)
                    {
                        // Целевой блок справа от условия: плавный вход сверху
                        DrawOrthogonalPath(new[]
                        {
                            rightStart,
                            new Point(yesLayout.CenterX, rightStart.Y),
                            new Point(yesLayout.CenterX, yesLayout.Top)
                        }, YesColor);
                    }
                    else if (yesLayout.Top > srcLayout.Bottom)
                    {
                        // Целевой блок строго снизу: выход вправо, спуск в межузловую полосу и поворот к центру
                        double exitX = srcLayout.Left + srcLayout.Width + 24;
                        double midY = (srcLayout.Bottom + yesLayout.Top) / 2.0;
                        DrawOrthogonalPath(new[]
                        {
                            rightStart,
                            new Point(exitX, rightStart.Y),
                            new Point(exitX, midY),
                            new Point(yesLayout.CenterX, midY),
                            new Point(yesLayout.CenterX, yesLayout.Top)
                        }, YesColor);
                    }
                    else
                    {
                        // Ветка «Да» идет наверх или на том же уровне: обход справа
                        double rightX = Math.Max(srcLayout.Left + srcLayout.Width, yesLayout.Left + yesLayout.Width) + 36;
                        double midY = yesLayout.Top - 14;
                        DrawOrthogonalPath(new[]
                        {
                            rightStart,
                            new Point(rightX, rightStart.Y),
                            new Point(rightX, midY),
                            new Point(yesLayout.CenterX, midY),
                            new Point(yesLayout.CenterX, yesLayout.Top)
                        }, YesColor);
                    }
                }

                // Ветка «Нет» (красная пунктирная)
                int noTarget = 0;
                if (int.TryParse(srcItem.NextStep2, out int pTarget) && pTarget > 0)
                {
                    noTarget = pTarget;
                }

                // Ветка не должна указывать на сам проверяемый узел (исключаем зацикленный тупик)
                if (noTarget > 0 && noTarget != srcItem.LineNumber && layoutMap.TryGetValue(noTarget, out var noLayout))
                {
                    Point leftStart = new Point(srcLayout.Left, srcLayout.CenterY);
                    AddLabel("Нет", new Point(leftStart.X - 30, leftStart.Y - 14), NoColor);

                    // Локальный расчет коридора только по узлам в вертикальном пролете этой стрелки
                    double spanTop = Math.Min(srcLayout.Top, noLayout.Top) - 20;
                    double spanBottom = Math.Max(srcLayout.Bottom, noLayout.Bottom) + 20;
                    double localMinLeft = Math.Min(srcLayout.Left, noLayout.Left);
                    double rightBound = Math.Max(srcLayout.Left, noLayout.Left) + 20;
                    foreach (var nl in layoutMap.Values)
                    {
                        if (nl.Bottom >= spanTop && nl.Top <= spanBottom && nl.Left < rightBound && nl.Left < localMinLeft)
                        {
                            localMinLeft = nl.Left;
                        }
                    }
                    double corridorX = Math.Max(10.0, localMinLeft - 35.0 - (noBranchOffsetIndex * 24.0));
                    noBranchOffsetIndex++;

                    int inCount = incomingLeftMap.GetValueOrDefault(noTarget, 0);
                    incomingLeftMap[noTarget] = inCount + 1;
                    double targetY = (inCount == 0)
                        ? noLayout.CenterY 
                        : (noLayout.CenterY + (inCount % 2 == 1 ? -1 : 1) * Math.Ceiling(inCount / 2.0) * 12);

                    if (noLayout.Top <= srcLayout.Top || noTarget <= srcItem.LineNumber)
                    {
                        // Обратный переход наверх (цикл / повтор)
                        Point targetLeft = new Point(noLayout.Left, targetY);

                        DrawOrthogonalPath(new[]
                        {
                            leftStart,
                            new Point(corridorX, leftStart.Y),
                            new Point(corridorX, targetY),
                            targetLeft
                        }, NoColor, isDashed: true);
                    }
                    else
                    {
                        // Переход вперед по ветке «Нет»
                        double midY = noLayout.Top - 12;
                        Point targetTop = new Point(noLayout.CenterX, noLayout.Top);

                        DrawOrthogonalPath(new[]
                        {
                            leftStart,
                            new Point(corridorX, leftStart.Y),
                            new Point(corridorX, midY),
                            new Point(noLayout.CenterX, midY),
                            targetTop
                        }, NoColor, isDashed: true);
                    }
                }

                continue;
            }

            // ОБЫЧНЫЙ ШАГ / СТАРТ:
            // Если указан 0, стрелка никуда не идет (нет перехода)
            int nextTarget = (int)srcItem.NextStep;

            if (nextTarget > 0 && nextTarget != srcItem.LineNumber && layoutMap.TryGetValue(nextTarget, out var nextLayout))
            {
                Point start = new Point(srcLayout.CenterX, srcLayout.Bottom);
                Point end = new Point(nextLayout.CenterX, nextLayout.Top);

                if (Math.Abs(start.X - end.X) < 4)
                {
                    DrawOrthogonalPath(new[] { start, end }, LineColor);
                }
                else if (end.Y > start.Y)
                {
                    double midY = start.Y + (end.Y - start.Y) / 2;
                    DrawOrthogonalPath(new[]
                    {
                        start,
                        new Point(start.X, midY),
                        new Point(end.X, midY),
                        end
                    }, LineColor);
                }
                else
                {
                    // Обратный цикл
                    double rightX = Math.Max(srcLayout.Left + srcLayout.Width, nextLayout.Left + nextLayout.Width) + 35;
                    double midY = nextLayout.Top - 12;
                    Point rightStart = new Point(srcLayout.Left + srcLayout.Width, srcLayout.CenterY);
                    DrawOrthogonalPath(new[]
                    {
                        rightStart,
                        new Point(rightX, rightStart.Y),
                        new Point(rightX, midY),
                        new Point(nextLayout.CenterX, midY),
                        new Point(nextLayout.CenterX, nextLayout.Top)
                    }, LineColor);
                }
            }
        }

        // 2. Отрисовка самих блоков поверх стрелок
        foreach (var item in list)
        {
            var layout = layoutMap[item.LineNumber];
            var nodeElement = CreateNodeVisual(layout, _selectedItems.Contains(item));
            Canvas.SetLeft(nodeElement, layout.Left);
            Canvas.SetTop(nodeElement, layout.Top);
            GraphCanvas.Children.Add(nodeElement);
        }

        if (keepSelection && _selectedItems.Any())
        {
            UpdateSidePanel();
        }
    }

    private FrameworkElement CreateNodeVisual(NodeLayout n, bool isSelected)
    {
        string shape = n.Shape;
        var item = n.Item;

        var container = new Border
        {
            Width = n.Width,
            Height = n.Height,
            Cursor = Cursors.SizeAll,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            SnapsToDevicePixels = true
        };
        Panel.SetZIndex(container, isSelected ? 100 : 1);

        FrameworkElement contentVisual;

        if (shape.Contains("start") || shape.Contains("старт"))
        {
            var cv = new Canvas { Width = n.Width, Height = n.Height };
            var poly = new Polygon
            {
                Points = new PointCollection
                {
                    new Point(0, 0),
                    new Point(n.Width, 0),
                    new Point(n.Width, Math.Round(n.Height * 0.65)),
                    new Point(Math.Round(n.Width / 2.0), n.Height),
                    new Point(0, Math.Round(n.Height * 0.65))
                },
                Fill = new SolidColorBrush(Color.FromRgb(200, 245, 214)),
                Stroke = isSelected ? new SolidColorBrush(SelectedBorderColor) : new SolidColorBrush(Color.FromRgb(22, 163, 74)),
                StrokeThickness = isSelected ? 3.0 : 1.6
            };
            if (isSelected)
            {
                poly.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = SelectedBorderColor,
                    BlurRadius = 8,
                    ShadowDepth = 0,
                    Opacity = 0.85
                };
            }
            cv.Children.Add(poly);

            var label = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(item.TaskDescription) ? "Старт процесса" : item.TaskDescription,
                FontWeight = FontWeights.Bold,
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(20, 83, 45)),
                Width = n.Width,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, Math.Round(n.Height * 0.22), 0, 0)
            };
            cv.Children.Add(label);
            contentVisual = cv;
        }
        else if (shape.Contains("finish") || shape.Contains("заверш") || shape.Contains("end"))
        {
            var cv = new Canvas { Width = n.Width, Height = n.Height };
            var poly = new Polygon
            {
                Points = new PointCollection
                {
                    new Point(Math.Round(n.Width / 2.0), 0),
                    new Point(n.Width, Math.Round(n.Height * 0.35)),
                    new Point(n.Width, n.Height),
                    new Point(0, n.Height),
                    new Point(0, Math.Round(n.Height * 0.35))
                },
                Fill = new SolidColorBrush(Color.FromRgb(207, 250, 254)),
                Stroke = isSelected ? new SolidColorBrush(SelectedBorderColor) : new SolidColorBrush(Color.FromRgb(8, 145, 178)),
                StrokeThickness = isSelected ? 3.0 : 1.6
            };
            if (isSelected)
            {
                poly.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = SelectedBorderColor,
                    BlurRadius = 8,
                    ShadowDepth = 0,
                    Opacity = 0.85
                };
            }
            cv.Children.Add(poly);

            var label = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(item.TaskDescription) ? "Завершение процесса" : item.TaskDescription,
                FontWeight = FontWeights.Bold,
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(21, 94, 117)),
                Width = n.Width,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, Math.Round(n.Height * 0.45), 0, 0)
            };
            cv.Children.Add(label);
            contentVisual = cv;
        }
        else if (shape.Contains("cond") || shape.Contains("услов"))
        {
            var cv = new Canvas { Width = n.Width, Height = n.Height };
            var poly = new Polygon
            {
                Points = new PointCollection
                {
                    new Point(0, Math.Round(n.Height / 2.0)),
                    new Point(18, 0),
                    new Point(n.Width - 18, 0),
                    new Point(n.Width, Math.Round(n.Height / 2.0)),
                    new Point(n.Width - 18, n.Height),
                    new Point(18, n.Height)
                },
                Fill = new SolidColorBrush(Color.FromRgb(254, 226, 226)),
                Stroke = isSelected ? new SolidColorBrush(SelectedBorderColor) : new SolidColorBrush(Color.FromRgb(220, 38, 38)),
                StrokeThickness = isSelected ? 3.0 : 1.6
            };
            if (isSelected)
            {
                poly.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = SelectedBorderColor,
                    BlurRadius = 8,
                    ShadowDepth = 0,
                    Opacity = 0.85
                };
            }
            cv.Children.Add(poly);

            var label = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(item.TaskDescription) ? "Проверка параметров" : item.TaskDescription,
                FontWeight = FontWeights.SemiBold,
                FontSize = 11.5,
                Foreground = new SolidColorBrush(Color.FromRgb(127, 29, 29)),
                Width = n.Width - 36,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(18, Math.Round(n.Height * 0.2), 0, 0)
            };
            cv.Children.Add(label);
            contentVisual = cv;
        }
        else
        {
            // Стандартное действие / карточка шага 1С
            var card = new Border
            {
                Width = n.Width,
                Height = n.Height,
                Background = new SolidColorBrush(Color.FromRgb(255, 253, 231)),
                BorderBrush = isSelected ? new SolidColorBrush(SelectedBorderColor) : new SolidColorBrush(Color.FromRgb(220, 211, 158)),
                BorderThickness = new Thickness(isSelected ? 2.5 : 1.0),
                CornerRadius = new CornerRadius(3)
            };
            if (isSelected)
            {
                card.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = SelectedBorderColor,
                    BlurRadius = 8,
                    ShadowDepth = 0,
                    Opacity = 0.85
                };
            }

            var dock = new DockPanel();

            // Верхняя плашка с исполнителем
            var header = new Border
            {
                Height = 22,
                Background = new SolidColorBrush(Color.FromRgb(255, 249, 196)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(235, 216, 112)),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(6, 2, 6, 2)
            };
            DockPanel.SetDock(header, Dock.Top);

            var headerDock = new DockPanel();
            var stepNum = new TextBlock
            {
                Text = $"#{item.LineNumber}",
                FontSize = 10,
                FontFamily = new FontFamily("Consolas, monospace"),
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(133, 77, 14)),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(stepNum, Dock.Left);
            headerDock.Children.Add(stepNum);

            string roleTitle = string.IsNullOrWhiteSpace(item.Role) ? "Исполнитель" : item.Role;
            var role = new TextBlock
            {
                Text = $" 👤 {roleTitle}",
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(113, 63, 18)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = n.Width - 45
            };
            headerDock.Children.Add(role);
            header.Child = headerDock;
            dock.Children.Add(header);

            // Текст действия
            var desc = new TextBlock
            {
                Text = item.TaskDescription,
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 2, 6, 2)
            };
            dock.Children.Add(desc);
            card.Child = dock;
            contentVisual = card;
        }

        var hostCanvas = new Canvas
        {
            Width = n.Width,
            Height = n.Height
        };
        hostCanvas.Children.Add(contentVisual);

        bool isFinishNode = shape.Contains("finish") || shape.Contains("заверш") || shape.Contains("end");
        bool isCondNode = shape.Contains("cond") || shape.Contains("услов");

        if (!isFinishNode)
        {
            if (isCondNode)
            {
                // Правый зеленый порт «Да»
                var yesPort = CreatePortEllipse(item, "yes", Color.FromRgb(22, 163, 74), "Ветка «Да»: потяните к блоку (двойной клик — отвязать)");
                Canvas.SetLeft(yesPort, n.Width - 6);
                Canvas.SetTop(yesPort, n.Height / 2.0 - 6);
                hostCanvas.Children.Add(yesPort);

                // Левый красный порт «Нет»
                var noPort = CreatePortEllipse(item, "no", Color.FromRgb(220, 38, 38), "Ветка «Нет»: потяните к блоку (двойной клик — отвязать)");
                Canvas.SetLeft(noPort, -6);
                Canvas.SetTop(noPort, n.Height / 2.0 - 6);
                hostCanvas.Children.Add(noPort);
            }
            else
            {
                // Нижний порт перехода
                var nextPort = CreatePortEllipse(item, "next", Color.FromRgb(51, 65, 85), "Потяните к следующему блоку (двойной клик — отвязать)");
                Canvas.SetLeft(nextPort, n.Width / 2.0 - 6);
                Canvas.SetTop(nextPort, n.Height - 6);
                hostCanvas.Children.Add(nextPort);
            }
        }

        container.Child = hostCanvas;

        // Навешиваем события перетаскивания и выбора (движение и отпускание обрабатываются на GraphCanvas с надежным CaptureMouse)
        container.MouseLeftButtonDown += (s, e) => Node_MouseLeftButtonDown(item, e);
        container.Tag = item;

        return container;
    }

    private Ellipse CreatePortEllipse(ChecklistItem item, string portType, Color fillColor, string toolTip)
    {
        var port = new Ellipse
        {
            Width = 12,
            Height = 12,
            Fill = new SolidColorBrush(fillColor),
            Stroke = Brushes.White,
            StrokeThickness = 2,
            Cursor = Cursors.Cross,
            ToolTip = toolTip
        };
        Panel.SetZIndex(port, 50);

        port.MouseLeftButtonDown += (s, e) => Port_MouseLeftButtonDown(item, portType, port, e);
        port.MouseMove += (s, e) => Port_MouseMove(port, e);
        port.MouseLeftButtonUp += (s, e) => Port_MouseLeftButtonUp(port, e);
        return port;
    }

    private void Port_MouseLeftButtonDown(ChecklistItem item, string portType, Ellipse port, MouseButtonEventArgs e)
    {
        this.Focus();
        e.Handled = true;

        if (e.ClickCount == 2)
        {
            SaveStateForUndo();
            if (portType == "no") item.NextStep2 = "";
            else item.NextStep = 0;
            SetSelection(new[] { item });
            UpdateSidePanel();
            Redraw(keepSelection: true);
            return;
        }

        _isConnectingPort = true;
        _connectFromItem = item;
        _connectPortType = portType;
        _hoveredTargetItem = null;

        if (_currentLayouts.TryGetValue(item.LineNumber, out var srcLayout))
        {
            _connectStartPoint = portType switch
            {
                "yes" => new Point(srcLayout.Left + srcLayout.Width, srcLayout.CenterY),
                "no" => new Point(srcLayout.Left, srcLayout.CenterY),
                _ => new Point(srcLayout.CenterX, srcLayout.Bottom)
            };
        }
        else
        {
            _connectStartPoint = e.GetPosition(GraphCanvas);
        }

        var lineColor = portType == "yes" ? YesColor : (portType == "no" ? NoColor : SelectedBorderColor);
        _tempConnectLine = new Line
        {
            X1 = _connectStartPoint.X,
            Y1 = _connectStartPoint.Y,
            X2 = _connectStartPoint.X,
            Y2 = _connectStartPoint.Y,
            Stroke = new SolidColorBrush(lineColor),
            StrokeThickness = 2.5,
            StrokeDashArray = new DoubleCollection { 5, 3 },
            IsHitTestVisible = false
        };
        Panel.SetZIndex(_tempConnectLine, 500);
        GraphCanvas.Children.Add(_tempConnectLine);

        port.CaptureMouse();
    }

    private void Port_MouseMove(Ellipse port, MouseEventArgs e)
    {
        if (!_isConnectingPort || _tempConnectLine == null) return;

        var cur = e.GetPosition(GraphCanvas);
        _tempConnectLine.X2 = cur.X;
        _tempConnectLine.Y2 = cur.Y;

        if (_dropHighlightRect != null)
        {
            GraphCanvas.Children.Remove(_dropHighlightRect);
            _dropHighlightRect = null;
        }
        _hoveredTargetItem = null;

        foreach (var layout in _currentLayouts.Values)
        {
            if (_connectFromItem != null && layout.Item.LineNumber == _connectFromItem.LineNumber) continue;
            if (cur.X >= layout.Left - 8 && cur.X <= layout.Left + layout.Width + 8 &&
                cur.Y >= layout.Top - 8 && cur.Y <= layout.Top + layout.Height + 8)
            {
                _hoveredTargetItem = layout.Item;
                _dropHighlightRect = new Rectangle
                {
                    Width = layout.Width + 10,
                    Height = layout.Height + 10,
                    Stroke = new SolidColorBrush(SelectedBorderColor),
                    StrokeThickness = 2.5,
                    StrokeDashArray = new DoubleCollection { 4, 2 },
                    RadiusX = 6,
                    RadiusY = 6,
                    IsHitTestVisible = false
                };
                Canvas.SetLeft(_dropHighlightRect, layout.Left - 5);
                Canvas.SetTop(_dropHighlightRect, layout.Top - 5);
                Panel.SetZIndex(_dropHighlightRect, 450);
                GraphCanvas.Children.Add(_dropHighlightRect);
                break;
            }
        }
        e.Handled = true;
    }

    private void Port_MouseLeftButtonUp(Ellipse port, MouseButtonEventArgs e)
    {
        if (!_isConnectingPort) return;

        port.ReleaseMouseCapture();
        if (_tempConnectLine != null)
        {
            GraphCanvas.Children.Remove(_tempConnectLine);
            _tempConnectLine = null;
        }
        if (_dropHighlightRect != null)
        {
            GraphCanvas.Children.Remove(_dropHighlightRect);
            _dropHighlightRect = null;
        }

        if (_connectFromItem != null && _hoveredTargetItem != null && _hoveredTargetItem != _connectFromItem)
        {
            SaveStateForUndo();
            if (_connectPortType == "no")
            {
                _connectFromItem.NextStep2 = _hoveredTargetItem.LineNumber.ToString();
            }
            else
            {
                _connectFromItem.NextStep = _hoveredTargetItem.LineNumber;
            }
            SetSelection(new[] { _connectFromItem });
            UpdateSidePanel();
            Redraw(keepSelection: true);
        }

        _isConnectingPort = false;
        _connectFromItem = null;
        _hoveredTargetItem = null;
        e.Handled = true;
    }

    private void Node_MouseLeftButtonDown(ChecklistItem item, MouseButtonEventArgs e)
    {
        this.Focus();

        // Ctrl+клик: добавление/снятие блока в мультивыделении
        if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            var nextSel = new List<ChecklistItem>(_selectedItems);
            if (nextSel.Contains(item)) nextSel.Remove(item);
            else nextSel.Add(item);
            SetSelection(nextSel);
            UpdateSidePanel();
            Redraw(keepSelection: true);
            e.Handled = true;
            return;
        }

        // Если кликнули по блоку, не входящему в текущую группу — сбрасываем выбор на этот один блок
        bool selChanged = !_selectedItems.Contains(item);
        if (selChanged)
        {
            SetSelection(new[] { item });
        }

        _isDragging = true;
        _draggedItem = item;
        _dragStartMouse = e.GetPosition(GraphCanvas);
        _dragInitialPositions.Clear();
        foreach (var sel in _selectedItems)
        {
            _dragInitialPositions[sel] = ((double)sel.X, (double)sel.Y);
        }

        var items = GetCurrentItems();
        if (items != null) _preDragSnapshot = CloneItems(items);

        if (selChanged)
        {
            UpdateSidePanel();
            Redraw(keepSelection: true);
        }

        // Захват мыши на сам GraphCanvas (он никогда не пересоздается при Redraw!)
        GraphCanvas.CaptureMouse();
        e.Handled = true;
    }

    private void FinishNodeDrag()
    {
        if (!_isDragging) return;

        bool moved = _dragInitialPositions.Any(kv =>
            Math.Abs((double)kv.Key.X - kv.Value.X) > 1 || Math.Abs((double)kv.Key.Y - kv.Value.Y) > 1);
        if (moved && _preDragSnapshot != null)
        {
            SaveStateForUndo(_preDragSnapshot);
        }
        _preDragSnapshot = null;
        _dragInitialPositions.Clear();

        _isDragging = false;
        _draggedItem = null;
        if (GraphCanvas.IsMouseCaptured)
        {
            GraphCanvas.ReleaseMouseCapture();
        }
        Redraw(keepSelection: true);
    }

    private void Canvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        this.Focus();
        if (e.ClickCount == 2)
        {
            _lastCanvasMenuPoint = e.GetPosition(GraphCanvas);
            OpenCanvasContextMenuAtMouse();
            e.Handled = true;
            return;
        }

        // Выделение областью (рамкой) работает ТОЛЬКО при зажатом Ctrl
        if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            _marqueeStartPoint = e.GetPosition(GraphCanvas);
            _isRightMarqueePending = true;
            _isDrawingMarquee = false;
            _marqueeBaseSelection = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift
                ? new List<ChecklistItem>(_selectedItems)
                : new List<ChecklistItem>();
            GraphCanvas.CaptureMouse();
            e.Handled = true;
            return;
        }

        // ЛКМ по пустому фону без Ctrl: потянуть — двигать схему, короткий клик — снять выделение
        _isPanning = true;
        _panMoved = false;
        _panStartScreen = e.GetPosition(GraphScroller);
        _panStartOffset = new Point(GraphScroller.HorizontalOffset, GraphScroller.VerticalOffset);
        GraphCanvas.CaptureMouse();
        e.Handled = true;
    }

    private void Canvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDragging)
        {
            FinishNodeDrag();
            e.Handled = true;
            return;
        }

        if (_isPanning)
        {
            FinishPanning(e.GetPosition(GraphCanvas));
            e.Handled = true;
            return;
        }

        if (_isRightMarqueePending)
        {
            FinishMarquee(e.GetPosition(GraphCanvas));
            e.Handled = true;
        }
    }

    private void Canvas_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_isDragging)
        {
            FinishNodeDrag();
        }
        if (_isPanning)
        {
            _isPanning = false;
            _panMoved = false;
            GraphCanvas.Cursor = null;
        }
        if (_isRightMarqueePending)
        {
            FinishMarquee(Mouse.GetPosition(GraphCanvas));
        }
    }

    private void FinishMarquee(Point pos)
    {
        if (GraphCanvas.IsMouseCaptured) GraphCanvas.ReleaseMouseCapture();
        if (_marqueeRect != null)
        {
            GraphCanvas.Children.Remove(_marqueeRect);
            _marqueeRect = null;
        }

        _isRightMarqueePending = false;
        _isDrawingMarquee = false;
        UpdateSidePanel();
        Redraw(keepSelection: true);
    }

    private void FinishPanning(Point pos)
    {
        if (!_isPanning) return;
        bool moved = _panMoved;
        _isPanning = false;
        _panMoved = false;
        GraphCanvas.Cursor = null;
        if (GraphCanvas.IsMouseCaptured) GraphCanvas.ReleaseMouseCapture();

        // Если это был короткий клик ЛКМ по пустому месту без сдвига — сбрасываем выделение
        if (!moved)
        {
            SetSelection(Array.Empty<ChecklistItem>());
            UpdateSidePanel();
            Redraw();
        }
    }

    private void OpenCanvasContextMenuAtMouse()
    {
        if (CanvasAddMenu == null) return;
        bool hasClip = _clipboardBlocks.Count > 0;
        if (CtxPasteSeparator != null) CtxPasteSeparator.Visibility = hasClip ? Visibility.Visible : Visibility.Collapsed;
        if (CtxPasteMenuItem != null)
        {
            CtxPasteMenuItem.Visibility = hasClip ? Visibility.Visible : Visibility.Collapsed;
            CtxPasteMenuItem.Header = $"📋 Вставить скопированные ({_clipboardBlocks.Count})";
        }
        CanvasAddMenu.PlacementTarget = GraphCanvas;
        CanvasAddMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        CanvasAddMenu.IsOpen = true;
    }

    private void Canvas_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
    }

    private static bool IsPointInsideNode(DependencyObject? source)
    {
        DependencyObject? cur = source;
        while (cur != null)
        {
            if (cur is FrameworkElement fe && fe.Tag is ChecklistItem) return true;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return false;
    }

    private void Canvas_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        this.Focus();
        // На ПКМ перетаскивания больше нет — только контекстное меню по пустому месту
        if (!IsPointInsideNode(e.OriginalSource as DependencyObject))
        {
            _lastCanvasMenuPoint = e.GetPosition(GraphCanvas);
            OpenCanvasContextMenuAtMouse();
        }
        e.Handled = true;
    }

    private void Canvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (_isPanning)
        {
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                FinishPanning(e.GetPosition(GraphCanvas));
                return;
            }
            var curScreen = e.GetPosition(GraphScroller);
            double dx = curScreen.X - _panStartScreen.X;
            double dy = curScreen.Y - _panStartScreen.Y;
            if (!_panMoved && (Math.Abs(dx) > 4.0 || Math.Abs(dy) > 4.0))
            {
                _panMoved = true;
                GraphCanvas.Cursor = Cursors.ScrollAll;
            }
            if (_panMoved)
            {
                GraphScroller.ScrollToHorizontalOffset(Math.Max(0, _panStartOffset.X - dx));
                GraphScroller.ScrollToVerticalOffset(Math.Max(0, _panStartOffset.Y - dy));
            }
            e.Handled = true;
            return;
        }

        if (_isDragging)
        {
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                FinishNodeDrag();
                return;
            }

            var curPos = e.GetPosition(GraphCanvas);
            double deltaX = Math.Round((curPos.X - _dragStartMouse.X) / 10.0) * 10.0;
            double deltaY = Math.Round((curPos.Y - _dragStartMouse.Y) / 10.0) * 10.0;

            double minDx = deltaX, minDy = deltaY;
            foreach (var kv in _dragInitialPositions)
            {
                if (kv.Value.X + minDx < 10) minDx = 10 - kv.Value.X;
                if (kv.Value.Y + minDy < 10) minDy = 10 - kv.Value.Y;
            }

            foreach (var kv in _dragInitialPositions)
            {
                kv.Key.X = (decimal)(Math.Round((kv.Value.X + minDx) / 10.0) * 10.0);
                kv.Key.Y = (decimal)(Math.Round((kv.Value.Y + minDy) / 10.0) * 10.0);
            }

            Redraw(keepSelection: true);
            e.Handled = true;
            return;
        }

        if (!_isRightMarqueePending) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            FinishMarquee(e.GetPosition(GraphCanvas));
            return;
        }

        var cur = e.GetPosition(GraphCanvas);
        double dist = Math.Sqrt(Math.Pow(cur.X - _marqueeStartPoint.X, 2) + Math.Pow(cur.Y - _marqueeStartPoint.Y, 2));
        if (!_isDrawingMarquee && dist < 5.0) return;

        _isDrawingMarquee = true;
        double rx = Math.Min(_marqueeStartPoint.X, cur.X);
        double ry = Math.Min(_marqueeStartPoint.Y, cur.Y);
        double rw = Math.Abs(cur.X - _marqueeStartPoint.X);
        double rh = Math.Abs(cur.Y - _marqueeStartPoint.Y);

        var hitItems = new List<ChecklistItem>(_marqueeBaseSelection);
        foreach (var layout in _currentLayouts.Values)
        {
            bool intersects = !(layout.Left + layout.Width < rx || layout.Left > rx + rw ||
                                layout.Top + layout.Height < ry || layout.Top > ry + rh);
            if (intersects && !hitItems.Contains(layout.Item))
            {
                hitItems.Add(layout.Item);
            }
        }

        bool changed = hitItems.Count != _selectedItems.Count || hitItems.Any(it => !_selectedItems.Contains(it));
        if (changed)
        {
            SetSelection(hitItems);
            Redraw(keepSelection: true);
        }

        if (_marqueeRect == null)
        {
            _marqueeRect = new Rectangle
            {
                Fill = new SolidColorBrush(Color.FromArgb(32, 37, 99, 235)),
                Stroke = new SolidColorBrush(SelectedBorderColor),
                StrokeThickness = 1.5,
                StrokeDashArray = new DoubleCollection { 5, 3 },
                IsHitTestVisible = false
            };
            Panel.SetZIndex(_marqueeRect, 600);
        }
        if (!GraphCanvas.Children.Contains(_marqueeRect))
        {
            GraphCanvas.Children.Add(_marqueeRect);
        }
        _marqueeRect.Width = rw;
        _marqueeRect.Height = rh;
        Canvas.SetLeft(_marqueeRect, rx);
        Canvas.SetTop(_marqueeRect, ry);
        e.Handled = true;
    }

    private void Canvas_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
    }

    private void CtxAddStart_Click(object sender, RoutedEventArgs e) => AddNewBlockAtMenu("Start", "Старт процесса");
    private void CtxAddAction_Click(object sender, RoutedEventArgs e) => AddNewBlockAtMenu("Activity", "Новое действие");
    private void CtxAddCondition_Click(object sender, RoutedEventArgs e) => AddNewBlockAtMenu("Condition", "Проверка условий");
    private void CtxAddFinish_Click(object sender, RoutedEventArgs e) => AddNewBlockAtMenu("Finish", "Завершить работу");
    private void CtxPaste_Click(object sender, RoutedEventArgs e) => PasteClipboardBlocks(_lastCanvasMenuPoint.X, _lastCanvasMenuPoint.Y);

    private void AddNewBlockAtMenu(string shapeType, string defaultDesc)
    {
        double x = Math.Round((_lastCanvasMenuPoint.X - 95.0) / 10.0) * 10.0;
        double y = Math.Round((_lastCanvasMenuPoint.Y - 25.0) / 10.0) * 10.0;
        AddNewBlock(shapeType, defaultDesc, Math.Max(20.0, x), Math.Max(20.0, y));
    }

    private void UserControl_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase)
        {
            return; // Идет ввод текста в поле справа
        }

        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;

        // Ctrl+Z = Откат назад
        if (ctrl && e.Key == Key.Z && !shift)
        {
            Undo();
            e.Handled = true;
            return;
        }

        // Ctrl+Y или Ctrl+Shift+Z = Откат вперед
        if ((ctrl && e.Key == Key.Y) || (ctrl && shift && e.Key == Key.Z))
        {
            Redo();
            e.Handled = true;
            return;
        }

        // Ctrl+C = Копировать выбранные блоки
        if (ctrl && e.Key == Key.C)
        {
            CopySelectedBlocks();
            e.Handled = true;
            return;
        }

        // Ctrl+V = Вставить блоки
        if (ctrl && e.Key == Key.V)
        {
            PasteClipboardBlocks();
            e.Handled = true;
            return;
        }

        // Ctrl+A = Выделить все блоки
        if (ctrl && e.Key == Key.A)
        {
            var all = GetCurrentItems();
            if (all != null && all.Any())
            {
                SetSelection(all);
                UpdateSidePanel();
                Redraw(keepSelection: true);
            }
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Delete || e.Key == Key.Back)
        {
            if (_selectedItems.Any())
            {
                DeleteBlockBtn_Click(sender, new RoutedEventArgs());
                e.Handled = true;
            }
        }
    }

    // =========================================================================
    // ПРАВАЯ МИНИ-ПАНЕЛЬ: Свойства выбранного блока и мультивыделения
    // =========================================================================

    private void UpdateSidePanel()
    {
        _suppressSidePanelEvents = true;

        bool hasClip = _clipboardBlocks.Count > 0;
        if (PastePlaceholderBtn != null) PastePlaceholderBtn.Visibility = hasClip ? Visibility.Visible : Visibility.Collapsed;
        if (MultiPasteBtn != null) MultiPasteBtn.Visibility = hasClip ? Visibility.Visible : Visibility.Collapsed;

        if (_selectedItems.Count == 0)
        {
            NoSelectionPlaceholder.Visibility = Visibility.Visible;
            if (MultiSelectionPanel != null) MultiSelectionPanel.Visibility = Visibility.Collapsed;
            BlockPropertiesForm.Visibility = Visibility.Collapsed;
            SelectedNodeBadge.Visibility = Visibility.Collapsed;
            _suppressSidePanelEvents = false;
            return;
        }

        if (_selectedItems.Count > 1)
        {
            NoSelectionPlaceholder.Visibility = Visibility.Collapsed;
            BlockPropertiesForm.Visibility = Visibility.Collapsed;
            if (MultiSelectionPanel != null) MultiSelectionPanel.Visibility = Visibility.Visible;
            if (MultiSelectionCountText != null) MultiSelectionCountText.Text = $"Выбрано блоков: {_selectedItems.Count}";
            SelectedNodeBadge.Visibility = Visibility.Visible;
            SelectedNodeNumberText.Text = $"×{_selectedItems.Count}";
            _suppressSidePanelEvents = false;
            return;
        }

        if (MultiSelectionPanel != null) MultiSelectionPanel.Visibility = Visibility.Collapsed;
        _selectedItem = _selectedItems[0];

        NoSelectionPlaceholder.Visibility = Visibility.Collapsed;
        BlockPropertiesForm.Visibility = Visibility.Visible;
        SelectedNodeBadge.Visibility = Visibility.Visible;
        SelectedNodeNumberText.Text = $"#{_selectedItem.LineNumber}";

        PropDescBox.Text = _selectedItem.TaskDescription ?? "";
        PropRoleBox.Text = _selectedItem.Role ?? "";

        // Вид фигуры
        string shape = (_selectedItem.ShapeType ?? "").ToLowerInvariant();
        if (shape.Contains("start") || shape.Contains("старт"))
            PropShapeCombo.SelectedIndex = 0;
        else if (shape.Contains("cond") || shape.Contains("услов"))
            PropShapeCombo.SelectedIndex = 2;
        else if (shape.Contains("finish") || shape.Contains("заверш") || shape.Contains("end"))
            PropShapeCombo.SelectedIndex = 3;
        else
            PropShapeCombo.SelectedIndex = 1;

        bool isCond = PropShapeCombo.SelectedIndex == 2;
        bool isFinish = PropShapeCombo.SelectedIndex == 3;

        BranchNoSection.Visibility = isCond ? Visibility.Visible : Visibility.Collapsed;
        RoleSection.Visibility = (PropShapeCombo.SelectedIndex == 1) ? Visibility.Visible : Visibility.Collapsed;
        NextStepLabel.Text = isCond ? "Ветка «Да» (если условие выполнено):" : "Куда переходить дальше (След. шаг):";
        NextStepLabel.Visibility = isFinish ? Visibility.Collapsed : Visibility.Visible;
        PropNextStepCombo.Visibility = isFinish ? Visibility.Collapsed : Visibility.Visible;

        // Наполняем выпадающий список доступных шагов (БЕЗ РУЧНОГО ВВОДА ЦИФРАМИ!)
        PopulateStepCombo(PropNextStepCombo, (int)_selectedItem.NextStep);

        if (isCond)
        {
            int noStep = 0;
            int.TryParse(_selectedItem.NextStep2, out noStep);
            PopulateStepCombo(PropNextStep2Combo, noStep);
        }

        _suppressSidePanelEvents = false;
    }

    private class StepComboOption
    {
        public int StepNumber { get; set; }
        public string Title { get; set; } = "";
        public override string ToString() => Title;
    }

    private void PopulateStepCombo(ComboBox combo, int currentTarget)
    {
        combo.Items.Clear();

        combo.Items.Add(new StepComboOption
        {
            StepNumber = 0,
            Title = "🚫 [0] Нет перехода (стрелка никуда не идет)"
        });

        var items = GetCurrentItems();
        if (items != null)
        {
            foreach (var step in items)
            {
                if (_selectedItem != null && step.LineNumber == _selectedItem.LineNumber)
                {
                    continue; // Не ссылаться на самого себя напрямую в простом списке
                }

                string shapeName = (step.ShapeType ?? "").ToLowerInvariant();
                string icon = "⚙";
                if (shapeName.Contains("start") || shapeName.Contains("старт")) icon = "▶";
                else if (shapeName.Contains("cond") || shapeName.Contains("услов")) icon = "◇";
                else if (shapeName.Contains("finish") || shapeName.Contains("заверш")) icon = "⏹";

                string desc = string.IsNullOrWhiteSpace(step.TaskDescription) ? "(без описания)" : step.TaskDescription;
                if (desc.Length > 28) desc = desc.Substring(0, 26) + "...";

                combo.Items.Add(new StepComboOption
                {
                    StepNumber = step.LineNumber,
                    Title = $"{icon} [#{step.LineNumber}] {desc}"
                });
            }
        }

        // Выбираем соответствующий элемент
        int selectIdx = 0;
        for (int i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is StepComboOption opt && opt.StepNumber == currentTarget)
            {
                selectIdx = i;
                break;
            }
        }
        combo.SelectedIndex = selectIdx;
    }

    private void PropDescBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressSidePanelEvents || _selectedItem == null) return;
        _selectedItem.TaskDescription = PropDescBox.Text;
        Redraw(keepSelection: true);
    }

    private void PropRoleBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressSidePanelEvents || _selectedItem == null) return;
        _selectedItem.Role = PropRoleBox.Text;
        Redraw(keepSelection: true);
    }

    private void PropShapeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSidePanelEvents || _selectedItem == null) return;
        SaveStateForUndo();
        switch (PropShapeCombo.SelectedIndex)
        {
            case 0: _selectedItem.ShapeType = "Start"; break;
            case 1: _selectedItem.ShapeType = "Activity"; break;
            case 2: _selectedItem.ShapeType = "Condition"; break;
            case 3: _selectedItem.ShapeType = "Finish"; _selectedItem.NextStep = 0; break;
        }
        UpdateSidePanel();
        Redraw(keepSelection: true);
    }

    private void PropNextStepCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSidePanelEvents || _selectedItem == null) return;
        if (PropNextStepCombo.SelectedItem is StepComboOption opt)
        {
            SaveStateForUndo();
            _selectedItem.NextStep = opt.StepNumber;
            Redraw(keepSelection: true);
        }
    }

    private void PropNextStep2Combo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSidePanelEvents || _selectedItem == null) return;
        if (PropNextStep2Combo.SelectedItem is StepComboOption opt)
        {
            SaveStateForUndo();
            _selectedItem.NextStep2 = opt.StepNumber > 0 ? opt.StepNumber.ToString() : "";
            Redraw(keepSelection: true);
        }
    }

    private void CopyBlocksBtn_Click(object sender, RoutedEventArgs e) => CopySelectedBlocks();
    private void PasteBlocksBtn_Click(object sender, RoutedEventArgs e) => PasteClipboardBlocks();

    private void CopySelectedBlocks()
    {
        if (_selectedItems.Count == 0) return;
        _clipboardBlocks = CloneItems(_selectedItems);
        UpdateSidePanel();
    }

    private void PasteClipboardBlocks(double? targetX = null, double? targetY = null)
    {
        var items = GetCurrentItems();
        if (items == null || _clipboardBlocks.Count == 0) return;

        SaveStateForUndo();
        double minX = (double)_clipboardBlocks.Min(b => b.X);
        double minY = (double)_clipboardBlocks.Min(b => b.Y);

        double dx = 40, dy = 40;
        if (targetX.HasValue && targetY.HasValue)
        {
            dx = Math.Round((targetX.Value - minX) / 10.0) * 10.0;
            dy = Math.Round((targetY.Value - minY) / 10.0) * 10.0;
        }
        else
        {
            while (items.Any(it => Math.Abs((double)it.X - (minX + dx)) < 30 && Math.Abs((double)it.Y - (minY + dy)) < 30))
            {
                dx += 30;
                dy += 30;
                if (dx > 240) break;
            }
        }

        int baseNum = items.Count;
        var oldToNew = new Dictionary<int, int>();
        for (int i = 0; i < _clipboardBlocks.Count; i++)
        {
            oldToNew[_clipboardBlocks[i].LineNumber] = baseNum + i + 1;
        }

        var pasted = new List<ChecklistItem>();
        for (int i = 0; i < _clipboardBlocks.Count; i++)
        {
            var b = _clipboardBlocks[i];
            int newNum = baseNum + i + 1;
            int oldNext = (int)b.NextStep;
            int.TryParse(b.NextStep2, out int oldNext2);

            var cloned = new ChecklistItem
            {
                LineNumber = newNum,
                TaskDescription = b.TaskDescription,
                Role = b.Role,
                ShapeType = b.ShapeType,
                X = (decimal)Math.Max(20.0, Math.Round(((double)b.X + dx) / 10.0) * 10.0),
                Y = (decimal)Math.Max(20.0, Math.Round(((double)b.Y + dy) / 10.0) * 10.0),
                NextStep = (oldNext > 0 && oldToNew.TryGetValue(oldNext, out int mappedNext)) ? mappedNext : 0,
                NextStep2 = (oldNext2 > 0 && oldToNew.TryGetValue(oldNext2, out int mappedNext2)) ? mappedNext2.ToString() : ""
            };
            items.Add(cloned);
            pasted.Add(cloned);
        }

        SetSelection(pasted);
        UpdateSidePanel();
        Redraw(keepSelection: true);
    }

    private void DeleteBlockBtn_Click(object sender, RoutedEventArgs e)
    {
        var items = GetCurrentItems();
        if (items == null || _selectedItems.Count == 0) return;

        SaveStateForUndo();
        var toDelete = _selectedItems.ToHashSet();
        foreach (var del in toDelete)
        {
            items.Remove(del);
        }

        var oldToNew = new Dictionary<int, int>();
        for (int i = 0; i < items.Count; i++)
        {
            oldToNew[items[i].LineNumber] = i + 1;
        }

        for (int i = 0; i < items.Count; i++)
        {
            items[i].LineNumber = i + 1;
            int ns = (int)items[i].NextStep;
            items[i].NextStep = (ns > 0 && oldToNew.TryGetValue(ns, out int m1)) ? m1 : 0;

            if (int.TryParse(items[i].NextStep2, out int n2) && n2 > 0 && oldToNew.TryGetValue(n2, out int m2))
                items[i].NextStep2 = m2.ToString();
            else
                items[i].NextStep2 = "";
        }

        SetSelection(Array.Empty<ChecklistItem>());
        UpdateSidePanel();
        Redraw();
    }

    // =========================================================================
    // ПАЛИТРА: Быстрое добавление новых блоков
    // =========================================================================

    private void AddStartBtn_Click(object sender, RoutedEventArgs e) => AddNewBlock("Start", "Старт процесса");
    private void AddActionBtn_Click(object sender, RoutedEventArgs e) => AddNewBlock("Activity", "Новое действие");
    private void AddConditionBtn_Click(object sender, RoutedEventArgs e) => AddNewBlock("Condition", "Проверка условий");
    private void AddFinishBtn_Click(object sender, RoutedEventArgs e) => AddNewBlock("Finish", "Завершить работу");

    private static (double X, double Y) FindFreeBlockPosWpf(IEnumerable<ChecklistItem> items, double startX, double startY)
    {
        double x = Math.Max(20.0, Math.Round(startX / 10.0) * 10.0);
        double y = Math.Max(20.0, Math.Round(startY / 10.0) * 10.0);
        var list = items.ToList();
        for (int step = 0; step < 12; step++)
        {
            bool clash = list.Any(it => Math.Abs((double)it.X - x) < 120 && Math.Abs((double)it.Y - y) < 50);
            if (!clash) break;
            x += 40;
            y += 40;
        }
        return (x, y);
    }

    private void AddNewBlock(string shapeType, string defaultDesc, double? customX = null, double? customY = null)
    {
        var items = GetCurrentItems();
        if (items == null) return;

        SaveStateForUndo();
        int nextNum = items.Count + 1;
        double newX = 220;
        double newY = 40;

        if (customX.HasValue && customY.HasValue)
        {
            newX = Math.Max(20.0, Math.Round(customX.Value / 10.0) * 10.0);
            newY = Math.Max(20.0, Math.Round(customY.Value / 10.0) * 10.0);
        }
        else if (_selectedItem != null)
        {
            // Рядом с выделенным блоком
            (newX, newY) = FindFreeBlockPosWpf(items, (double)_selectedItem.X + 230.0, (double)_selectedItem.Y);
        }
        else if (items.Any() && GraphScroller != null)
        {
            // В центр текущей видимой области окна (без падения далеко вниз за скролл)
            double vpW = GraphScroller.ViewportWidth > 100 ? GraphScroller.ViewportWidth : 600.0;
            double vpH = GraphScroller.ViewportHeight > 100 ? GraphScroller.ViewportHeight : 450.0;
            double centerX = GraphScroller.HorizontalOffset + vpW / 2.0 - 95.0;
            double centerY = GraphScroller.VerticalOffset + vpH / 2.0 - 30.0;
            (newX, newY) = FindFreeBlockPosWpf(items, centerX, centerY);
        }

        var newItem = new ChecklistItem
        {
            LineNumber = nextNum,
            TaskDescription = $"{defaultDesc} {nextNum}",
            Role = shapeType == "Activity" ? "Исполнитель" : "",
            ShapeType = shapeType,
            X = (decimal)newX,
            Y = (decimal)newY,
            NextStep = 0,
            NextStep2 = ""
        };

        items.Add(newItem);
        SetSelection(new[] { newItem });
        UpdateSidePanel();
        Redraw(keepSelection: true);

        if (GraphScroller != null && !customX.HasValue)
        {
            // Плавно подкручиваем только если новый блок оказался у края видимой области
            if (newX < GraphScroller.HorizontalOffset || newX + 220 > GraphScroller.HorizontalOffset + GraphScroller.ViewportWidth)
                GraphScroller.ScrollToHorizontalOffset(Math.Max(0, newX - 60));
            if (newY < GraphScroller.VerticalOffset || newY + 90 > GraphScroller.VerticalOffset + GraphScroller.ViewportHeight)
                GraphScroller.ScrollToVerticalOffset(Math.Max(0, newY - 60));
        }
    }

    // =========================================================================
    // ДЕЙСТВИЯ: Выгрузка XML и Сохранение
    // =========================================================================

    private void ExportXmlBtn_Click(object sender, RoutedEventArgs e)
    {
        var items = GetCurrentItems();
        if (items == null || !items.Any())
        {
            MessageBox.Show("В схеме нет блоков для выгрузки!", "Внимание", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        string title = GetCurrentTemplateTitle();
        var sfd = new SaveFileDialog
        {
            Title = "Выгрузить XML-схему для 1С",
            Filter = "Файлы XML (*.xml)|*.xml|Все файлы (*.*)|*.*",
            FileName = SanitizeFileName(title) + ".xml"
        };

        if (sfd.ShowDialog() == true)
        {
            try
            {
                string xml = XmlDiagramExporter.GenerateXml(title, items);
                File.WriteAllText(sfd.FileName, xml, Encoding.UTF8);
                MessageBox.Show($"Схема «{title}» успешно выгружена!\n\nФайл:\n{sfd.FileName}\n\nТеперь в форме шаблона 1С нажмите «Загрузить XML».",
                                "Выгрузка завершена", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Ошибка сохранения XML: " + ex.Message, "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void ImportXmlBtn_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new OpenFileDialog
        {
            Title = "Загрузить схему из XML-файла",
            Filter = "Файлы XML (*.xml)|*.xml|Все файлы (*.*)|*.*"
        };

        if (ofd.ShowDialog() == true)
        {
            try
            {
                var xml = File.ReadAllText(ofd.FileName, Encoding.UTF8);
                var doc = XDocument.Parse(xml);
                var diag = doc.Element("Diagram");
                if (diag == null)
                {
                    MessageBox.Show("В выбранном файле не найден корневой элемент <Diagram>.", "Ошибка формата", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var nodeElements = diag.Elements("Node").ToList();
                if (!nodeElements.Any())
                {
                    MessageBox.Show("В файле XML не найдено ни одного шага (<Node>).", "Пустой файл", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                var items = GetCurrentItems();
                if (items == null) return;

                SaveStateForUndo();
                items.Clear();

                for (int i = 0; i < nodeElements.Count; i++)
                {
                    var node = nodeElements[i];
                    int id = int.TryParse(node.Attribute("Id")?.Value, out int nid) ? nid : (i + 1);
                    string shape = node.Attribute("Type")?.Value ?? "Activity";
                    decimal x = decimal.TryParse(node.Attribute("X")?.Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out decimal nx) ? nx : 220m;
                    decimal y = decimal.TryParse(node.Attribute("Y")?.Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out decimal ny) ? ny : (40 + i * 110);
                    decimal nextStep = decimal.TryParse(node.Attribute("NextId")?.Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out decimal nnext) ? nnext : 0m;
                    string nextStep2 = node.Attribute("NextId2")?.Value ?? "";
                    string role = node.Attribute("Role")?.Value ?? (shape == "Activity" ? "Исполнитель" : "");
                    string desc = node.Value?.Trim() ?? $"Шаг {id}";

                    items.Add(new ChecklistItem
                    {
                        LineNumber = id,
                        TaskDescription = desc,
                        Role = role,
                        ShapeType = shape,
                        X = x,
                        Y = y,
                        NextStep = nextStep > 0 ? nextStep : 0,
                        NextStep2 = nextStep2
                    });
                }

                var first = items.FirstOrDefault();
                SetSelection(first != null ? new[] { first } : Array.Empty<ChecklistItem>());
                UpdateSidePanel();
                Redraw();
                MessageBox.Show($"Схема успешно загружена ({items.Count} шагов)!", "Импорт XML", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Ошибка при чтении XML: {ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void SaveTo1CBtn_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show("Изменения схемы успешно применены!\n\nЕсли вы подключены к веб-серверу 1С, нажмите кнопку «Обновить всё» в верхней панели для синхронизации, либо используйте «Выгрузить XML для 1С» для прямой загрузки в 1С.",
                        "Сохранение схемы", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private static string SanitizeFileName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Регламент_1С";
        char[] invalid = System.IO.Path.GetInvalidFileNameChars();
        string clean = new string(name.Where(c => !invalid.Contains(c)).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(clean) ? "Регламент_1С" : clean;
    }

    private void DrawOrthogonalPath(Point[] points, Color color, bool isDashed = false)
    {
        if (points.Length < 2) return;

        var pathGeometry = new PathGeometry();
        var pathFigure = new PathFigure { StartPoint = points[0] };
        for (int i = 1; i < points.Length; i++)
        {
            pathFigure.Segments.Add(new LineSegment(points[i], true));
        }
        pathGeometry.Figures.Add(pathFigure);

        var path = new System.Windows.Shapes.Path
        {
            Data = pathGeometry,
            Stroke = new SolidColorBrush(color),
            StrokeThickness = 1.6
        };

        if (isDashed)
        {
            path.StrokeDashArray = new DoubleCollection { 4, 3 };
        }
        GraphCanvas.Children.Add(path);

        // Стрелка на конце пути (Manhattan)
        Point end = points[points.Length - 1];
        Point prev = points[points.Length - 2];
        DrawArrowHead(prev, end, color);
    }

    private void DrawArrowHead(Point p1, Point p2, Color color)
    {
        double angle = Math.Atan2(p2.Y - p1.Y, p2.X - p1.X);
        const double arrowLength = 9.0;
        const double arrowAngle = Math.PI / 6.0;

        var pA = new Point(p2.X - arrowLength * Math.Cos(angle - arrowAngle),
                           p2.Y - arrowLength * Math.Sin(angle - arrowAngle));
        var pB = new Point(p2.X - arrowLength * Math.Cos(angle + arrowAngle),
                           p2.Y - arrowLength * Math.Sin(angle + arrowAngle));

        var fig = new PathFigure { StartPoint = p2 };
        fig.Segments.Add(new LineSegment(pA, true));
        fig.Segments.Add(new LineSegment(pB, true));

        var geo = new PathGeometry();
        geo.Figures.Add(fig);

        var path = new System.Windows.Shapes.Path
        {
            Data = geo,
            Fill = new SolidColorBrush(color),
            Stroke = new SolidColorBrush(color),
            StrokeThickness = 1.0
        };
        GraphCanvas.Children.Add(path);
    }

    private void AddLabel(string text, Point pos, Color color)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(color),
            Background = new SolidColorBrush(Color.FromArgb(220, 255, 255, 255)),
            Padding = new Thickness(2, 0, 2, 0)
        };
        Canvas.SetLeft(tb, pos.X);
        Canvas.SetTop(tb, pos.Y);
        GraphCanvas.Children.Add(tb);
    }
}
