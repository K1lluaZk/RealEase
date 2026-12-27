using Microsoft.EntityFrameworkCore.Storage;
using RealEase.Infrastructure.Interfaces;
using RealEase.Persistence.Context;

namespace RealEase.Infrastructure.Core
{
    public class UnitOfWork : IUnitOfWork
    {
        private readonly RealEaseDbContext _context;
        private IDbContextTransaction? _transaction;

        public UnitOfWork(RealEaseDbContext context)
        {
            _context = context;
        }

        public async Task<int> CompleteAsync()
        {
            return await _context.SaveChangesAsync();
        }

        public async Task BeginTransactionAsync()
        {
            _transaction = await _context.Database.BeginTransactionAsync();
        }

        public async Task CommitTransactionAsync()
        {
            if (_transaction is null)
                throw new InvalidOperationException("No hay una transacción activa para confirmar.");

            await _transaction.CommitAsync();
            await _transaction.DisposeAsync();
            _transaction = null;
        }

        public async Task RollbackTransactionAsync()
        {
            // Si la transacción nunca llegó a abrirse no hay nada que revertir;
            // así no se oculta el error original con una NullReferenceException.
            if (_transaction is null)
                return;

            await _transaction.RollbackAsync();
            await _transaction.DisposeAsync();
            _transaction = null;
        }

        public void Dispose()
        {
            _transaction?.Dispose();
            _transaction = null;
        }
    }
}