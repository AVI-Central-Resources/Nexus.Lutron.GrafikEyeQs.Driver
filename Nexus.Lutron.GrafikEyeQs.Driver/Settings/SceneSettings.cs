using Nexus.Driver.Architecture.Configuration;

namespace Nexus.Lutron.GrafikEyeQs.Driver.Settings
{
    [NexusComponentSettings("Scene Control", driverType: typeof(LutronGrafikEyeQsDriver), "AddSceneControl", "Method to add a new Scene control to program.")]
    public class SceneSettings : INexusSettings
    {
        public string Name { get; set; }

        [NexusNumberField("Integration ID", Min = 1, Max = 255, DefaultValue = 2, Required = true)]
        public uint IntegrationId { get; set; } = 2;

        [NexusNumberField("Component Number", Min = 1, Max = 255, DefaultValue = 1, Required = true)]
        public uint ComponentNumber { get; set; } = 1;
    }
}
