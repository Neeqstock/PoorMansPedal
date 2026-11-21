using NITHlibrary.Tools.Ports.Discovery;

namespace PedalForPoors.Behaviors
{
    /// <summary>
    /// Discovery behavior that responds when NITHphoneWrapper devices are discovered.
    /// The NithDeviceDiscoveryService automatically handles the network communication.
    /// This behavior just logs and notifies when a phone is found.
    /// </summary>
    public class PhoneDiscoveryBehavior : IDeviceDiscoveryBehavior
    {
        /// <summary>
        /// Called when a NITHphoneWrapper device is discovered on the network.
        /// The discovery service has already sent our IP to the phone.
        /// </summary>
        public void OnDeviceDiscovered(DeviceInfo device)
        {
            // Only handle NITHphoneWrapper devices
            if (device.DeviceType != "NITHphoneWrapper")
            {
                return;
            }

            Console.WriteLine($"[Discovery] Phone found: {device.DeviceIP}:{device.DevicePort}");
            Console.WriteLine($"[Discovery] Phone has been notified to send data to our port {device.ExpectedReceiverPort}");
            Console.WriteLine($"[Discovery] Phone discovery complete - ready to receive button presses");
        }
    }
}
