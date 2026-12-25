// --------------------------------------------------------------------------------------------------------------------
//      ____    ______   _____
//     /  _/___/_  __/  /__  / ____  ____
//     / // __ \/ /       / / / __ \/ __ \
//   _/ // /_/ / /       / /_/ /_/ / /_/ /
//  /___/\____/_/       /____|____/\____/ 
// --------------------------------------------------------------------------------------------------------------------
// Connect «Things» with microcontrollers without programming knowledge.
// MIT License
// --------------------------------------------------------------------------------------------------------------------
// (c) 2025 - 2026 Holger Freudenreich under MIT license
// --------------------------------------------------------------------------------------------------------------------

using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using System.Reflection;

namespace IotZoo.Shared;

public class NavMenuBase : ComponentBase, IDisposable
{
    [Inject]
    protected NavigationManager NavigationManager
    {
        get;
        set;
    } = null!;

    [Inject]
    protected IJSRuntime JsRuntime { get; set; } = null!;

    [Inject]
    protected ILogger<NavMenuBase> Logger
    {
        get; set;
    } = null!;

    private string selectedMenuItem = string.Empty;

    protected override void OnInitialized()
    {
        NavigationManager.LocationChanged += OnLocationChanged;
        SelectMenuItemForLocation();
    }

    private void OnLocationChanged(object? sender, Microsoft.AspNetCore.Components.Routing.LocationChangedEventArgs e)
    {
        SelectMenuItemForLocation();
        InvokeAsync(StateHasChanged);
    }

    private void SelectMenuItemForLocation()
    {
        string path = NavigationManager.ToBaseRelativePath(NavigationManager.Uri).Split('?')[0];

        string? menuItem = path.ToUpperInvariant() switch
        {
            "TOPICSHISTORY" => "Topics History",
            "KNOWNTOPICS" => "Known Topics",
            "DASHBOARDS" => "Dashboards",
            _ => null
        };

        if (menuItem != null)
        {
            selectedMenuItem = menuItem;
        }
        else if (selectedMenuItem is "Topics History" or "Known Topics")
        {
            selectedMenuItem = string.Empty;
        }
    }

    public void Dispose()
    {
        NavigationManager.LocationChanged -= OnLocationChanged;
    }

    protected async Task OpenMessageExplorer()
    {
        try
        {
            await JsRuntime.InvokeVoidAsync("openNewTab", "MessageExplorer");
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Could not open Message Explorer in a new tab");
        }
    }

    public string SelectedMenuItem
    {
        get => selectedMenuItem;
        set
        {
            try
            {
                if (string.IsNullOrEmpty(value) || value == selectedMenuItem)
                {
                    return;
                }
                selectedMenuItem = value;

                switch (value.ToUpper())
                {
                    case "PHILIPS HUE":
                        NavigationManager.NavigateTo("Hue");
                        break;
                    case "INSTRUCTIONS":
                    case "COMPONENT MANAGEMENT":
                    case "EXAMPLE PROJECTS":
                    case "MESSAGE EXPLORER":
                        // do nothing
                        break;

                    case "TIME ON A TM1637 4 DIGITS DISPLAY":
                        NavigationManager.NavigateTo("EXAMPLEPROJECTS01");
                        break;

                    case "TEMPERATURE ON A TM1637 6 DIGITS DISPLAY":
                        NavigationManager.NavigateTo("EXAMPLEPROJECTS02");
                        break;

                    case "HEART RATE ON A TM1637 4 DIGITS DISPLAY":
                        NavigationManager.NavigateTo("EXAMPLEPROJECTS03");
                        break;

                    case "CONTROL A PHILIPS HUE LAMP WITH A ROTARY ENCODER":
                        NavigationManager.NavigateTo("EXAMPLEPROJECTS04");
                        break;

                    case "CHEAPEST DIESEL PRICE ON A I2C LCD DISPLAY":
                        NavigationManager.NavigateTo("EXAMPLEPROJECTS05");
                        break;

                    case "SIMON SAYS RETRO GAME":
                        NavigationManager.NavigateTo("SimonSays");
                        break;

                    case "VIRTUAL ESP32 DEMO1":
                        NavigationManager.NavigateTo("VirtualEsp32Demo1");
                        break;

                    case "VIRTUAL ESP32 DEMO2":
                        NavigationManager.NavigateTo("VirtualEsp32Demo2");
                        break;

                    case "VIRTUAL ESP32 DEMO3":
                        NavigationManager.NavigateTo("VirtualEsp32Demo3");
                        break;

                    case "HOW DO RULES WORK":
                        NavigationManager.NavigateTo("HOWDORULESWORK");
                        break;

                    case "WHAT IS A TOPIC?":
                        NavigationManager.NavigateTo("INSTRUCTIONSKNOWNTOPICS");
                        break;
                    case "HOW DO DASHBOARDS WORK?":
                        NavigationManager.NavigateTo("INSTRUCTIONSDASHBOARD");
                        break;
                    case "PUBLISH TOPIC":
                        JsRuntime.InvokeVoidAsync("openNewTab", "PublishTopic");
                        break;

                    default:
                        NavigationManager.NavigateTo(value.Replace(" ", string.Empty));
                        break;
                }
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, $"{MethodBase.GetCurrentMethod()} failed!");
            }
        }
    }

    }
