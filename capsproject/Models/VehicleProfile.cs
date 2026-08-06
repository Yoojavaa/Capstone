namespace capsproject.Models
{
    public class VehicleProfile
    {
        public string Id { get; set; } = string.Empty;
        public string Brand { get; set; } = string.Empty;
        public string Model { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public int MaxWadingDepthCm { get; set; }
        public string Icon { get; set; } = "fa-car";

        public string DisplayName => string.IsNullOrWhiteSpace(Brand) && string.IsNullOrWhiteSpace(Model)
            ? Name
            : string.Join(' ', new[] { Brand, Model }.Where(part => !string.IsNullOrWhiteSpace(part)));
    }

    public enum VehiclePassability
    {
        Passable,
        NotPassable
    }
}
