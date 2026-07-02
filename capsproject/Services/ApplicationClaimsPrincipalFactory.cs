using System.Security.Claims;

using capsproject.Models;

using Microsoft.AspNetCore.Identity;

using Microsoft.Extensions.Options;



namespace capsproject.Services

{

    public class ApplicationClaimsPrincipalFactory : UserClaimsPrincipalFactory<ApplicationUser, IdentityRole>

    {

        public ApplicationClaimsPrincipalFactory(

            UserManager<ApplicationUser> userManager,

            RoleManager<IdentityRole> roleManager,

            IOptions<IdentityOptions> options)

            : base(userManager, roleManager, options)

        {

        }



        protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)

        {

            var identity = await base.GenerateClaimsAsync(user);

            identity.AddClaim(new Claim("FullName", user.FullName ?? user.Email ?? ""));

            return identity;

        }

    }

}


