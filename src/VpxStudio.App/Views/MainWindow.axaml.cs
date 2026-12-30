using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using VpxStudio.App.Services;
using VpxStudio.App.ViewModels;
using VpxStudio.Core.Catalog;

namespace VpxStudio.App.Views;

public partial class MainWindow : Window
{
    static MainWindow()
    {
        // A question that appears under the button just pressed is scrolled into view, so it is never asked off screen.
        IsVisibleProperty.Changed.AddClassHandler<StackPanel>((panel, change) =>
        {
            if (change.NewValue is true && panel.Classes.Contains("reveal"))
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(panel.BringIntoView, Avalonia.Threading.DispatcherPriority.Loaded);
            }
        });
    }

    public MainWindow()
    {
        InitializeComponent();
        Activated += (_, _) => Model?.IsInUse = true;
        Deactivated += (_, _) => Model?.IsInUse = false;
        Closed += (_, _) => Model?.IsInUse = false;

        AddHandler(ContextRequestedEvent, OnContextRequested, RoutingStrategies.Bubble);
        AddHandler(KeyDownEvent, OnPageKey, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnPagePointer, RoutingStrategies.Tunnel);
        PictureView.Tapped += (_, e) =>
        {
            if ((e.Source as Control)?.FindAncestorOfType<Button>(includeSelf: true) is null)
            {
                Model?.BackCommand.Execute(null);
            }
        };

        AuthorBox.ItemFilter = (typed, item) => item is TableAuthor author && author.Key.Contains(TableAuthors.KeyOf(typed ?? ""), StringComparison.Ordinal);
        AuthorBox.SelectionChanged += (_, _) =>
        {
            // Set when a name is picked from the list, or typed to its end.
            if (AuthorBox.SelectedItem is TableAuthor author)
            {
                Model?.Author = author;
            }
        };
        AuthorBox.GotFocus += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            // The names are there to choose from as soon as the box is entered, and typing begins a new one.
            AuthorBox.FindDescendantOfType<TextBox>()?.SelectAll();
            AuthorBox.IsDropDownOpen |= string.IsNullOrEmpty(AuthorBox.Text) && AuthorBox.IsKeyboardFocusWithin;
        });
        AuthorBox.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                TakeTypedAuthor();
            }
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        AuthorBox.LostFocus += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (!AuthorBox.IsKeyboardFocusWithin)
            {
                TakeTypedAuthor();
            }
        });

        // A wide picture leaves room for the rest of the page.
        TablePage.PropertyChanged += (_, change) =>
        {
            if (change.Property == BoundsProperty)
            {
                PictureSide.MaxWidth = Math.Max(240, TablePage.Bounds.Width * 0.46);
                DetailTitle.FontSize = TablePage.Bounds.Width < 1100 ? 26 : TablePage.Bounds.Width < 1700 ? 36 : 44;
                Model?.ClipWidth = (int)Math.Clamp(TablePage.Bounds.Height * RenderScaling, 640, 1920);
            }
        };

        // The backglass is as large as leaves the title and the launch button in sight.
        DetailScroll.PropertyChanged += (_, change) =>
        {
            if (change.Property == BoundsProperty)
            {
                BackglassPlace.MinHeight = Math.Min(DetailScroll.Bounds.Height * 0.48, (DetailScroll.Bounds.Width - 56) * 9 / 16);
            }
        };

        // In a narrow window the search field keeps its room, and the name and the count step aside.
        TopBar.PropertyChanged += (_, change) =>
        {
            if (change.Property == BoundsProperty)
            {
                AppName.IsVisible = ResultCount.IsVisible = TopBar.Bounds.Width >= 1000;
                TopButtons.Spacing = TopBar.Bounds.Width >= 1000 ? 16 : 8;
            }
        };

        // The grid fits as many cards to a row as its width allows.
        GridScroll.PropertyChanged += (_, change) =>
        {
            if (change.Property == BoundsProperty && DataContext is MainViewModel viewModel)
            {
                viewModel.SetGridWidth(GridScroll.Bounds.Width);
            }
        };
    }

    private MainViewModel? Model => DataContext as MainViewModel;

    /// <summary>True where the arrow keys move the text cursor, which they must go on doing.</summary>
    private static bool TakesArrows(object? source) =>
        source is Visual visual && (visual.FindAncestorOfType<TextBox>(includeSelf: true) is not null || visual.FindAncestorOfType<SelectableTextBlock>(includeSelf: true) is not null
            || visual.FindAncestorOfType<Slider>(includeSelf: true) is not null || visual.FindAncestorOfType<NumericUpDown>(includeSelf: true) is not null);

    private void OnClipMoved() => ClipImage.InvalidateVisual();

    /// <summary>Takes what was typed for the author it most likely means. An empty box means everyone, and a name nobody has changes nothing.</summary>
    private void TakeTypedAuthor()
    {
        if (Model is not { } model)
        {
            return;
        }

        var typed = AuthorBox.Text?.Trim() ?? "";
        model.Author = typed.Length == 0 ? null : model.Services.Authors.Guess(typed) ?? model.Author;
        ShowAuthor(model);
        AuthorBox.IsDropDownOpen = false;
    }

    private void ShowAuthor(MainViewModel model)
    {
        if (AuthorBox.Text != (model.Author?.Name ?? ""))
        {
            AuthorBox.Text = model.Author?.Name ?? "";
        }
    }

    private WheelWindow? _wheel;
    private GameDetail? _shown;

    /// <summary>The view goes with the window it was opened from.</summary>
    protected override void OnClosed(EventArgs e)
    {
        _wheel?.Close();
        base.OnClosed(e);
    }

    /// <summary>A right-click on a table, in the grid or on its page, offers what can be done with it.</summary>
    private void OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        var over = (e.Source as Control)?.GetSelfAndVisualAncestors().OfType<Control>().FirstOrDefault(control => control.DataContext is GameCard or LocalTableRow);
        if (over is null || Model is not { } model)
        {
            return;
        }

        var menu = new ContextMenu();
        if (over.DataContext is LocalTableRow one)
        {
            Fill(menu, one, model);
        }
        else if (over.DataContext is GameCard card)
        {
            model.Select(card);
            menu.Items.Add(new MenuItem { Header = "View table", Command = card.ViewCommand });
            var rows = model.Selected?.Installed ?? [];
            if (rows.Count > 0)
            {
                menu.Items.Add(new Separator());
            }

            if (rows.Count == 1)
            {
                Fill(menu, rows[0], model);
            }
            else
            {
                // A game can have several tables: each gets a menu of its own under its name.
                foreach (var row in rows)
                {
                    var item = new MenuItem { Header = new TextBlock { Text = row.Name } };
                    Fill(item, row, model);
                    menu.Items.Add(item);
                }
            }
        }

        menu.Open(over);
        e.Handled = true;
    }

    private static void Fill(ItemsControl menu, LocalTableRow row, MainViewModel model)
    {
        menu.Items.Add(new MenuItem
        {
            Header = "Play",
            Command = new AsyncRelayCommand(async () =>
            {
                await row.PlayCommand.ExecuteAsync(null);

                // Why it did not start is said on the table's page.
                model.IsViewing |= row.IsError;
            }, () => row.PlayCommand.CanExecute(null)),
        });
        menu.Items.Add(new MenuItem { Header = "Preferences…", Command = row.PreferencesCommand });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = row.IsFavorite ? "Remove from favorites" : "Add to favorites", Command = row.FavoriteCommand });
        if (row.OffersPrimary)
        {
            menu.Items.Add(new MenuItem { Header = "Make primary table", Command = row.PrimaryCommand });
        }

        menu.Items.Add(new MenuItem { Header = "Choose its game…", Command = row.MatchCommand });
        menu.Items.Add(new MenuItem { Header = "Show folder", Command = row.ShowFolderCommand });
        menu.Items.Add(new MenuItem
        {
            Header = "Remove…",
            Command = new AsyncRelayCommand(async () =>
            {
                // The question is asked on the table's page.
                model.IsViewing = true;
                await row.AskRemoveCommand.ExecuteAsync(null);
            }),
        });
    }

    /// <summary>Escape and Alt+Left go one step back; the arrows go to the next table, or to the next picture while one has the whole window.</summary>
    private void OnPageKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F11)
        {
            Model?.WheelCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (Model is not { } model || !(model.IsViewing || model.IsOnCollection))
        {
            return;
        }

        if (e.Key == Key.Escape || (e.Key == Key.Left && e.KeyModifiers == KeyModifiers.Alt) || e.Key == Key.BrowserBack)
        {
            model.BackCommand.Execute(null);
            e.Handled = true;
        }
        else if (!model.IsViewing)
        {
            // The other keys turn the pages of a table.
        }
        else if (model.IsPictureOpen && e.Key is Key.Left or Key.Right && e.KeyModifiers == KeyModifiers.None)
        {
            (e.Key == Key.Left ? model.Selected?.PreviousPictureCommand : model.Selected?.NextPictureCommand)?.Execute(null);
            e.Handled = true;
        }
        else if (e.Key is Key.Left or Key.Right && e.KeyModifiers == KeyModifiers.None && !TakesArrows(e.Source))
        {
            var step = e.Key == Key.Left ? model.PreviousTableCommand : model.NextTableCommand;
            if (step.CanExecute(null))
            {
                step.Execute(null);
            }

            e.Handled = true;
        }
    }

    private void OnPagePointer(object? sender, PointerPressedEventArgs e)
    {
        if (Model is { } model && (model.IsViewing || model.IsOnCollection) && e.GetCurrentPoint(this).Properties.IsXButton1Pressed)
        {
            model.BackCommand.Execute(null);
            e.Handled = true;
        }
    }

    /// <summary>
    /// The page starts at its top with the keyboard on its Back button; closing it puts the keyboard back on the
    /// table it was opened from. What the page covers can't be reached until then.
    /// </summary>
    private void OnModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is not MainViewModel model)
        {
            return;
        }

        if (e.PropertyName == nameof(MainViewModel.Author))
        {
            ShowAuthor(model);
        }

        if (e.PropertyName == nameof(MainViewModel.Selected))
        {
            // Another table's page begins at its top.
            _shown?.ClipMoved -= OnClipMoved;
            _shown = model.Selected;
            _shown?.ClipMoved += OnClipMoved;
            DetailScroll.Offset = default;
        }

        if (e.PropertyName is not (nameof(MainViewModel.IsViewing) or nameof(MainViewModel.IsOnCollection)))
        {
            return;
        }

        foreach (var covered in new Control[] { TopBar, ChoicesBar, GridArea })
        {
            KeyboardNavigation.SetTabNavigation(covered, model.IsViewing || model.IsOnCollection ? KeyboardNavigationMode.None : KeyboardNavigationMode.Continue);
        }

        KeyboardNavigation.SetTabNavigation(CollectionPage, model.IsViewing ? KeyboardNavigationMode.None : KeyboardNavigationMode.Continue);

        // The keyboard can only go to what is on screen already.
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (model.IsViewing)
            {
                DetailScroll.Offset = default;
                BackButton.Focus();
                return;
            }

            if (model.IsOnCollection)
            {
                CollectionBack.Focus();
                return;
            }

            if (e.PropertyName == nameof(MainViewModel.IsOnCollection))
            {
                CollectionButton.Focus();
                return;
            }

            Button? Card() => RowsList.GetVisualDescendants().OfType<Button>().FirstOrDefault(button => button.DataContext is GameCard { IsSelected: true });
            if (Card() is null && model.SelectedRow >= 0)
            {
                // The page has moved on to a table the grid was not scrolled to.
                RowsList.ScrollIntoView(model.SelectedRow);
                RowsList.UpdateLayout();
            }

            (Card() ?? (Control)SearchBox).Focus();
        }, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.PropertyChanged += OnModelChanged;
            var services = viewModel.Services;
            services.OpenLink = async uri => await Launcher.LaunchUriAsync(uri);
            services.ShowFolder = async folder => await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder));
            services.OpenFile = async file => await Launcher.LaunchFileInfoAsync(new FileInfo(file));
            services.PickGameSoftware = async () =>
            {
                var picked = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
                {
                    Title = "Choose the maker's file for the machine",
                    AllowMultiple = false,
                });
                return picked.Count > 0 ? Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(picked[0]) : null;
            };
            services.OpenSetup = () => new SetupWindow { DataContext = new SetupViewModel(services) }.ShowDialog(this);
            services.OpenSettings = async tab =>
            {
                var settings = new SettingsViewModel(services, tab);
                await new SettingsWindow { DataContext = settings }.ShowDialog(this);
                settings.Detach();

                // The Tables folder may have changed while the settings were open.
                await services.RefreshLibrary();
            };
            services.OpenControls = async () =>
            {
                var controls = new ControlsViewModel(services);
                _ = controls.LoadAsync();
                await new ControlsWindow { DataContext = controls }.ShowDialog(this);
            };
            services.OpenOnline = async () =>
            {
                var online = new OnlineViewModel(services);
                _ = online.LoadAsync();
                await new OnlineWindow { DataContext = online }.ShowDialog(this);
            };
            services.OpenWheel = startAt =>
            {
                if (_wheel is { } open)
                {
                    open.Activate();
                    return;
                }

                // It is a window of its own, on the screen this one is on, so that a game can come in front of it.
                _wheel = new WheelWindow { DataContext = new WheelViewModel(services, startAt), Position = Position };
                _wheel.Closed += async (_, _) =>
                {
                    _wheel = null;
                    Activate();
                    await services.RefreshLibrary();
                };
                _wheel.Show();
            };
            services.OpenMatch = tables => tables.Count == 0 ? Task.CompletedTask : new MatchWindow { DataContext = new MatchViewModel(services, tables) }.ShowDialog(this);
            services.OpenFixAll = () => new MaintenanceWindow { DataContext = new MaintenanceViewModel(services) }.ShowDialog(this);
            services.OpenPreferences = async table =>
            {
                var machine = new MachineSettingsViewModel(services, table);
                _ = machine.LoadAsync();
                await new MachineSettingsWindow { DataContext = machine }.ShowDialog(this);
            };
            if (GridScroll.Bounds.Width > 0)
            {
                viewModel.SetGridWidth(GridScroll.Bounds.Width);
            }
        }
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        SearchBox.Focus();
    }
}
