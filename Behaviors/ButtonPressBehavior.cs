using NITHlibrary.Nith.Internals;
using NITHlibrary.Nith.Module;

namespace PoorMansPedal.Behaviors
{
    /// <summary>
    /// NITH sensor behavior that detects button press/release events from ExtraData
    /// and triggers keyboard shortcuts using Windows SendInput API.
    /// </summary>
    public class ButtonPressBehavior : INithSensorBehavior
    {
        private readonly Services.KeyboardEmulator _keyboardEmulator;
        private bool _button1PreviousState = false;
        private bool _button2PreviousState = false;

        /// <summary>
        /// Gets or sets the keyboard shortcut for Button 1.
        /// </summary>
        public string Button1Shortcut { get; set; } = "Ctrl+C";

        /// <summary>
        /// Gets or sets the keyboard shortcut for Button 2.
        /// </summary>
        public string Button2Shortcut { get; set; } = "Ctrl+V";

        /// <summary>
        /// Initializes a new instance of the ButtonPressBehavior.
        /// </summary>
        public ButtonPressBehavior()
        {
            _keyboardEmulator = new Services.KeyboardEmulator();
        }

        /// <summary>
        /// Handles incoming sensor data to detect button state changes and trigger keyboard events.
        /// </summary>
        public void HandleData(NithSensorData nithData)
        {
            // Parse ExtraData to get button states
            var extraData = nithData.GetExtraData();

            // Process Button 1
            if (extraData.TryGetValue("button1", out string? button1Value))
            {
                bool button1CurrentState = button1Value.Equals("true", StringComparison.OrdinalIgnoreCase);
                
                if (button1CurrentState != _button1PreviousState)
                {
                    // Trigger on button PRESS (false -> true)
                    if (button1CurrentState)
                    {
                        _keyboardEmulator.SimulateKeystroke(Button1Shortcut);
                        Console.WriteLine($"Button 1: PRESSED - Simulating keystroke: {Button1Shortcut}");
                    }
                    else
                    {
                        Console.WriteLine($"Button 1: RELEASED");
                    }
                    
                    _button1PreviousState = button1CurrentState;
                }
            }

            // Process Button 2
            if (extraData.TryGetValue("button2", out string? button2Value))
            {
                bool button2CurrentState = button2Value.Equals("true", StringComparison.OrdinalIgnoreCase);
                
                if (button2CurrentState != _button2PreviousState)
                {
                    // Trigger on button PRESS (false -> true)
                    if (button2CurrentState)
                    {
                        _keyboardEmulator.SimulateKeystroke(Button2Shortcut);
                        Console.WriteLine($"Button 2: PRESSED - Simulating keystroke: {Button2Shortcut}");
                    }
                    else
                    {
                        Console.WriteLine($"Button 2: RELEASED");
                    }
                    
                    _button2PreviousState = button2CurrentState;
                }
            }
        }

        /// <summary>
        /// Updates the button shortcuts from settings.
        /// </summary>
        public void UpdateShortcuts(string button1Shortcut, string button2Shortcut)
        {
            Button1Shortcut = button1Shortcut;
            Button2Shortcut = button2Shortcut;
        }

        /// <summary>
        /// Resets the button states.
        /// </summary>
        public void Reset()
        {
            _button1PreviousState = false;
            _button2PreviousState = false;
        }
    }
}
