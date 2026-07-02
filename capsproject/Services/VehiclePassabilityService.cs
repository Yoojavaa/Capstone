using capsproject.Models;

namespace capsproject.Services
{
    public static class VehiclePassabilityService
    {
        private static readonly List<VehicleProfile> Profiles = new()
        {
            new() { Id = "motorcycle", Name = "Motorcycle", MaxWadingDepthCm = 20, Icon = "fa-motorcycle" },
            new() { Id = "sedan", Name = "Sedan", MaxWadingDepthCm = 25, Icon = "fa-car" },
            new() { Id = "hatchback", Name = "Hatchback", MaxWadingDepthCm = 30, Icon = "fa-car-side" },
            new() { Id = "suv", Name = "SUV", MaxWadingDepthCm = 40, Icon = "fa-truck-pickup" },
            new() { Id = "pickup", Name = "Pickup Truck", MaxWadingDepthCm = 50, Icon = "fa-truck-pickup" },
            new() { Id = "van", Name = "Van", MaxWadingDepthCm = 35, Icon = "fa-van-shuttle" },
            new() { Id = "truck", Name = "Heavy Truck", MaxWadingDepthCm = 60, Icon = "fa-truck" },
        };

        public static IReadOnlyList<VehicleProfile> GetAll() => Profiles;

        public static VehicleProfile GetProfile(string vehicleTypeId)
        {
            return Profiles.FirstOrDefault(p =>
                p.Id.Equals(vehicleTypeId, StringComparison.OrdinalIgnoreCase))
                ?? Profiles.First(p => p.Id == "sedan");
        }

        public static int GetMaxWadingDepthCm(string vehicleTypeId) =>
            GetProfile(vehicleTypeId).MaxWadingDepthCm;

        public static VehiclePassability Classify(decimal waterDepthCm, string vehicleTypeId)
        {
            return waterDepthCm < GetMaxWadingDepthCm(vehicleTypeId)
                ? VehiclePassability.Passable
                : VehiclePassability.NotPassable;
        }

        public static string GetPassabilityLabel(decimal waterDepthCm, string vehicleTypeId)
        {
            var profile = GetProfile(vehicleTypeId);
            return Classify(waterDepthCm, vehicleTypeId) == VehiclePassability.Passable
                ? $"Passable for {profile.Name} (flood {waterDepthCm:F0} cm < {profile.MaxWadingDepthCm} cm limit)"
                : $"Not passable for {profile.Name} (flood {waterDepthCm:F0} cm ≥ {profile.MaxWadingDepthCm} cm limit)";
        }
    }
}
