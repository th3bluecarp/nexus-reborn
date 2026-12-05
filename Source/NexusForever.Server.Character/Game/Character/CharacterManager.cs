using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NexusForever.API.Character.Client;
using NexusForever.Database.Query;
using NexusForever.Database.Query.Model;
using NexusForever.Database.Query.Repository;

namespace NexusForever.Server.Character.Game.Character
{
    public class CharacterManager
    {
        private static readonly ConcurrentDictionary<Identity, SemaphoreSlim> materialisationLocks = [];

        #region Dependency Injection

        private readonly IServiceProvider _serviceProvider;
        private readonly CharacterRepository _repository;
        private readonly CharacterAPIClient _apiClient;

        public CharacterManager(
            IServiceProvider serviceProvider,
            CharacterRepository repository,
            CharacterAPIClient apiClient)
        {
            _serviceProvider = serviceProvider;
            _repository      = repository;
            _apiClient       = apiClient;
        }

        #endregion

        /// <summary>
        /// Get an <see cref="Character"/> with the specified character identity.
        /// </summary>
        /// <remarks>
        /// If the character does not exist in the database it will be fetched from the API and saved to the local database.
        /// </remarks>
        /// <param name="identity">Identity of the <see cref="Character"/> to return.</param>
        public async Task<Character> GetCharacterRemoteAsync(Identity identity)
        {
            CharacterModel databaseModel = await _repository.GetCharacterAsync(identity.Id, identity.RealmId);
            if (databaseModel == null)
            {
                databaseModel = await MaterialiseCharacterAsync(identity);
                if (databaseModel == null)
                    return null;
            }

            var character = _serviceProvider.GetRequiredService<Character>();
            character.Initialise(databaseModel);
            return character;
        }

        private async Task<CharacterModel> MaterialiseCharacterAsync(Identity identity)
        {
            SemaphoreSlim materialisationLock = materialisationLocks.GetOrAdd(identity, _ => new SemaphoreSlim(1, 1));
            await materialisationLock.WaitAsync();
            try
            {
                // Commit only the replica in a separate scope. Other updates in the caller's context
                // retain their handler-level transaction boundary.
                await using (AsyncServiceScope scope = _serviceProvider.CreateAsyncScope())
                {
                    var repository = scope.ServiceProvider.GetRequiredService<CharacterRepository>();
                    CharacterModel databaseModel = await repository.GetCharacterAsync(identity.Id, identity.RealmId);
                    if (databaseModel == null)
                    {
                        API.Model.Character.Character apiModel = await _apiClient.GetCharacterAsync(identity.ToAPIIdentity());
                        if (apiModel == null)
                            return null;

                        repository.AddCharacter(apiModel.ToDatabaseCharacter());
                        var context = scope.ServiceProvider.GetRequiredService<QueryContext>();
                        await context.SaveChangesAsync();
                    }
                }

                return await _repository.GetCharacterAsync(identity.Id, identity.RealmId);
            }
            finally
            {
                materialisationLock.Release();
            }
        }
    }
}
