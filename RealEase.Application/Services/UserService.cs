using RealEase.Domain.Models;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using RealEase.Application.Contracts.Persistence;
using RealEase.Application.Dtos.User;
using RealEase.Application.Dtos.Contract;
using RealEase.Domain.Entities;
using RealEase.Infrastructure.Interfaces;

namespace RealEase.Application.Services
{
    public class UserService
    {
        private readonly ILogger<UserService> _logger;
        private readonly IUnitOfWork _unitOfWork;
        private readonly IUserRepository _userRepository;

        public UserService(IUnitOfWork unitOfWork, IUserRepository userRepository, ILogger<UserService> logger)
        {
            _logger = logger;
            _unitOfWork = unitOfWork;
            _userRepository = userRepository;
        }

        public async Task<List<UserDto>> GetAllUsersAsync()
        {
            var users = (await _userRepository.GetAllAsync()).ToList();
            return await MapWithAuthStatusAsync(users);
        }

        public async Task<List<ContractClientDto>> GetActiveContractClientsAsync()
        {
            var clients = await _userRepository.GetActiveClientsAsync();
            return clients.Select(user => new ContractClientDto(
                user.Id,
                $"{user.FirstName} {user.LastName}".Trim(),
                user.Email)).ToList();
        }

        public async Task<UserDto?> GetUserByIdAsync(Guid id) // ¡Cambiado a Guid!
        {
            var user = await _userRepository.GetByIdAsync(id);
            if (user == null) return null;

            return (await MapWithAuthStatusAsync([user]))[0];
        }

        public async Task<Guid> AddUserAsync(UserDto dto) // Retorna Guid
        {
            // public.users.id referencia auth.users.id; Auth es quien crea el UUID.
            if (dto.Id == Guid.Empty)
                return Guid.Empty;

            try
            {
                await _unitOfWork.BeginTransactionAsync();

                var user = new User
                {
                    Id = dto.Id,
                    FirstName = dto.FirstName,
                    LastName = dto.LastName,
                    Email = dto.Email,
                    PhoneNumber = dto.PhoneNumber,
                    ServiceArea = dto.ServiceArea,
                    Role = dto.Role,
                    IsActive = dto.IsActive,
                    CreatedAt = DateTime.UtcNow
                };

                await _userRepository.AddAsync(user);
                await _unitOfWork.CompleteAsync();
                await _unitOfWork.CommitTransactionAsync();
                return user.Id;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Error en UserService.AddUserAsync.");
                await _unitOfWork.RollbackTransactionAsync();
                return Guid.Empty;
            }
        }

        public async Task<bool> UpdateUserAsync(UserDto dto)
        {
            try
            {
                await _unitOfWork.BeginTransactionAsync();

                var user = await _userRepository.GetByIdAsync(dto.Id);
                if (user == null)
                {
                    await _unitOfWork.RollbackTransactionAsync();
                    return false;
                }

                user.FirstName = dto.FirstName;
                user.LastName = dto.LastName;
                user.Email = dto.Email;
                user.PhoneNumber = dto.PhoneNumber;
                user.ServiceArea = dto.ServiceArea;
                user.Role = dto.Role;
                user.IsActive = dto.IsActive;

                // Corregido: Llamada al método síncrono de IRepository
                _userRepository.Update(user);

                await _unitOfWork.CompleteAsync();
                await _unitOfWork.CommitTransactionAsync();
                return true;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Error en UserService.UpdateUserAsync.");
                await _unitOfWork.RollbackTransactionAsync();
                return false;
            }
        }

        public async Task<bool> DeleteUserAsync(Guid id) // ¡Cambiado a Guid!
        {
            try
            {
                await _unitOfWork.BeginTransactionAsync();

                var user = await _userRepository.GetByIdAsync(id);
                if (user == null)
                {
                    await _unitOfWork.RollbackTransactionAsync();
                    return false;
                }

                // Corregido: Pasa la entidad completa al método genérico síncrono Remove
                _userRepository.Remove(user);

                await _unitOfWork.CompleteAsync();
                await _unitOfWork.CommitTransactionAsync();
                return true;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Error en UserService.DeleteUserAsync.");
                await _unitOfWork.RollbackTransactionAsync();
                return false;
            }
        }

        public async Task<List<UserDto>> GetFilteredUsersAsync(string? name, string? role, bool? isActive = null)
        {
            // Acepta tanto el rol de la aplicación (client/agent/admin) como el guardado (guest/host/administrator).
            string[]? storageRoles = null;
            if (!string.IsNullOrWhiteSpace(role))
            {
                var normalized = UserRoles.Normalize(role);
                storageRoles = normalized switch
                {
                    UserRoles.Client => ["guest", "client", "cliente"],
                    UserRoles.Agent => ["host", "agent", "agente", "agente de ventas"],
                    UserRoles.Admin => ["administrator", "admin", "administrador"],
                    _ => [role.Trim().ToLowerInvariant()]
                };
            }

            var users = await _userRepository.GetFilteredAsync(name, storageRoles, isActive);
            return await MapWithAuthStatusAsync(users);
        }

        private async Task<List<UserDto>> MapWithAuthStatusAsync(IReadOnlyCollection<User> users)
        {
            if (users.Count == 0)
                return [];

            var authStatuses = await _userRepository.GetAuthStatusesAsync(users.Select(u => u.Id));

            return users.Select(user =>
            {
                var emailConfirmed = true;
                DateTime? lastSignInAt = null;
                if (authStatuses is not null)
                {
                    if (authStatuses.TryGetValue(user.Id, out var status))
                    {
                        emailConfirmed = status.EmailConfirmed;
                        lastSignInAt = status.LastSignInAt;
                    }
                    else
                    {
                        emailConfirmed = false;
                    }
                }

                return new UserDto
                {
                    Id = user.Id,
                    FirstName = user.FirstName,
                    LastName = user.LastName,
                    Email = user.Email,
                    PhoneNumber = user.PhoneNumber,
                    ServiceArea = user.ServiceArea,
                    Role = user.Role,
                    IsActive = user.IsActive,
                    EmailConfirmed = emailConfirmed,
                    LastSignInAt = lastSignInAt,
                    CreatedAt = user.CreatedAt
                };
            }).ToList();
        }
    }
}
