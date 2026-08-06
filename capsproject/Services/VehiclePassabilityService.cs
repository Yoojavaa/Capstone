using capsproject.Models;

namespace capsproject.Services
{
    public static class VehiclePassabilityService
    {
        private static readonly List<VehicleProfile> Profiles = new()
        {
            new() { Id = "yamaha-nmax", Brand = "Yamaha", Model = "NMAX", Name = "Motorcycle", MaxWadingDepthCm = 20, Icon = "fa-motorcycle" },
            new() { Id = "toyota-vios", Brand = "Toyota", Model = "Vios", Name = "Sedan", MaxWadingDepthCm = 25, Icon = "fa-car" },
            new() { Id = "honda-brio", Brand = "Honda", Model = "Brio", Name = "Hatchback", MaxWadingDepthCm = 30, Icon = "fa-car-side" },
            new() { Id = "toyota-fortuner", Brand = "Toyota", Model = "Fortuner", Name = "SUV", MaxWadingDepthCm = 40, Icon = "fa-truck-pickup" },
            new() { Id = "ford-ranger", Brand = "Ford", Model = "Ranger", Name = "Pickup Truck", MaxWadingDepthCm = 50, Icon = "fa-truck-pickup" },
            new() { Id = "toyota-hiace", Brand = "Toyota", Model = "HiAce", Name = "Van", MaxWadingDepthCm = 35, Icon = "fa-van-shuttle" },
            new() { Id = "isuzu-elf", Brand = "Isuzu", Model = "ELF", Name = "Heavy Truck", MaxWadingDepthCm = 60, Icon = "fa-truck" },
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
