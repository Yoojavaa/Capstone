namespace capsproject.Models
{
    public class VehicleProfile
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public int MaxWadingDepthCm { get; set; }
        public string Icon { get; set; } = "fa-car";
    }

    public enum VehiclePassability
    {
        Passable,
        NotPassable
    }
}
