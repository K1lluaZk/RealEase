using RealEase.Domain.Entities;
using RealEase.Domain.Models;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace RealEase.Application.Contracts.Persistence
{
    /// <summary>
    /// Interfaz de repositorio específica para la gestión de entidades de Usuario.
    /// Hereda las operaciones CRUD genéricas de IBaseRepository.
    /// </summary>
    public interface IUserRepository : IBaseRepository<User>
    {
        Task<User?> GetByIdAsync(Guid id);
        Task<User?> GetByEmailAsync(string email);
        Task<User?> GetByUsernameAsync(string username);
        Task<bool> ExistsByEmailAsync(string email);
        Task<bool> ExistsByUsernameAsync(string username);
        Task<List<User>> GetActiveClientsAsync();
        Task<List<User>> GetFilteredAsync(string? name, IReadOnlyCollection<string>? storageRoles, bool? isActive);
        Task<Dictionary<Guid, UserAuthStatus>?> GetAuthStatusesAsync(IEnumerable<Guid> userIds);
    }
}
