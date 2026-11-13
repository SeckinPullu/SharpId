using Microsoft.AspNetCore.Identity;

namespace SharpId.Application.Services;

internal sealed class IdentityHashingService
{
    public string Hash(string password) => new PasswordHasher<IdentityHashingService>().HashPassword(this, password);
}
