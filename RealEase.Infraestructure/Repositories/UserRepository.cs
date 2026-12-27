using Microsoft.EntityFrameworkCore;
using RealEase.Application.Contracts.Persistence;
using RealEase.Domain.Entities;
using RealEase.Infrastructure.Core;
using RealEase.Persistence.Context;
using System;
using System.Threading.Tasks;

namespace RealEase.Infrastructure.Repositories
{
    public class UserRepository : BaseRepository<User, Guid>, IUserRepository
    {
        public UserRepository(RealEaseDbContext db) : base(db)
        {
        }

        public async Task<bool> ExistsByEmailAsync(string email)
        {
            return await _dbSet.AnyAsync(u => u.Email == email);
        }

        public async Task<bool> ExistsByUsernameAsync(string username)
        {
            // El Email actúa como username único en este sistema
            return await _dbSet.AnyAsync(u => u.Email == username);
        }

        public async Task<User?> GetByEmailAsync(string email)
        {
            return await _dbSet.FirstOrDefaultAsync(u => u.Email == email);
        }

        public Task<List<User>> GetActiveClientsAsync() =>
            _dbSet.AsNoTracking()
                .Where(user => user.IsActive &&
                    (user.Role.ToLower() == "guest" || user.Role.ToLower() == "client" || user.Role.ToLower() == "cliente"))
                .OrderBy(user => user.LastName)
                .ThenBy(user => user.FirstName)
                .ToListAsync();

        /// <summary>
        /// Filtra usuarios en la base de datos (no en memoria). La búsqueda por nombre no distingue mayúsculas.
        /// </summary>
        public Task<List<User>> GetFilteredAsync(string? name, IReadOnlyCollection<string>? storageRoles, bool? isActive)
        {
            var query = _dbSet.AsNoTracking();

            if (!string.IsNullOrWhiteSpace(name))
            {
                var pattern = $"%{name.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_")}%";
                query = query.Where(u => EF.Functions.ILike(u.FirstName, pattern) || EF.Functions.ILike(u.LastName, pattern));
            }

            if (storageRoles is { Count: > 0 })
                query = query.Where(u => storageRoles.Contains(u.Role.ToLower()));

            if (isActive.HasValue)
                query = query.Where(u => u.IsActive == isActive.Value);

            return query.OrderBy(u => u.LastName).ThenBy(u => u.FirstName).ToListAsync();
        }

        public async Task<User?> GetByUsernameAsync(string username)
        {
            // Busca por email ya que es el campo de identificación único
            return await _dbSet.FirstOrDefaultAsync(u => u.Email == username);
        }

        public override async Task<User?> GetByIdAsync(Guid id)
        {
            return await _dbSet.FirstOrDefaultAsync(u => u.Id == id);
        }
    }
}
