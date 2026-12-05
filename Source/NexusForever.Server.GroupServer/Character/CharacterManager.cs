using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NexusForever.API.Character.Client;
using NexusForever.Database.Group;
using NexusForever.Database.Group.Model;
using NexusForever.Database.Group.Repository;

namespace NexusForever.Server.GroupServer.Character
{
    public class CharacterManager
    {
        private static readonly ConcurrentDictionary<Identity, SemaphoreSlim> materialisationLocks = [];

        private readonly Dictionary<Identity, Character> _characterCache = [];
        private readonly Dictionary<IdentityName, Character> _characterNameCache = [];

        #region Dependency Injection

        private readonly CharacterRepository _characterRepository;
        private readonly CharacterAPIClient _characterApiClient;
        private readonly IServiceProvider _serviceProvider;

        public CharacterManager(
            CharacterRepository characterRepository,
            CharacterAPIClient characterApiClient,
            IServiceProvider serviceProvider)
        {
            _characterRepository = characterRepository;
            _characterApiClient = characterApiClient;
            _serviceProvider = serviceProvider;
        }

        #endregion

        /// <summary>
        /// Get a character.
        /// </summary>
        /// <remarks>
        /// If the character does not exist in the database it will not be fetched from the API.
        /// </remarks>
        /// <param name="identity">Identity of the character to return.</param>
        public async Task<Character> GetCharacterAsync(Identity identity)
        {
            if (_characterCache.TryGetValue(identity, out Character cachedCharacter))
                return cachedCharacter;

            CharacterModel characterModel = await _characterRepository.GetCharacterAsync(identity.Id, identity.RealmId);
            if (characterModel == null)
                return null;

            return InitialiseCharacter(characterModel);
        }

        /// <summary>
        /// Get a character.
        /// </summary>
        /// <remarks>
        /// If the character does not exist in the database it will be fetched from the API and saved to the local database.
        /// </remarks>
        /// <param name="identity">Identity of the character to return.</param>
        public async Task<Character> GetCharacterRemoteAsync(Identity identity)
        {
            if (_characterCache.TryGetValue(identity, out Character cachedCharacter))
                return cachedCharacter;

            CharacterModel characterModel = await _characterRepository.GetCharacterAsync(identity.Id, identity.RealmId);
            if (characterModel == null)
            {
                characterModel = await MaterialiseCharacterAsync(identity);
                if (characterModel == null)
                    return null;
            }

            return InitialiseCharacter(characterModel);
        }

        /// <summary>
        /// Get a character.
        /// </summary>
        /// <remarks>
        /// If the character does not exist in the database it will be fetched from the API and saved to the local database.
        /// </remarks>
        /// <param name="identity">Identity of the character to return.</param>
        public async Task<Character> GetCharacterRemoteAsync(IdentityName identity)
        {
            if (_characterNameCache.TryGetValue(identity, out Character cachedCharacter))
                return cachedCharacter;

            CharacterModel characterModel = await _characterRepository.GetCharacterAsync(identity.Name, identity.RealmName);
            if (characterModel == null)
            {
                API.Model.Character.Character apiCharacter = await _characterApiClient.GetCharacterAsync(identity.ToAPIIdentityName());
                if (apiCharacter == null)
                    return null;

                var characterIdentity = new Identity
                {
                    Id = apiCharacter.Identity.Id,
                    RealmId = apiCharacter.Identity.RealmId
                };
                characterModel = await MaterialiseCharacterAsync(characterIdentity, apiCharacter);
            }

            return InitialiseCharacter(characterModel);
        }

        /// <summary>
        /// Persist a remotely fetched character before returning it to the caller. Player login publishes
        /// several independent messages at once; without this per-character critical section, scoped handlers
        /// can all observe a missing replica and try to insert the same primary key.
        /// </summary>
        private async Task<CharacterModel> MaterialiseCharacterAsync(Identity identity, API.Model.Character.Character apiCharacter = null)
        {
            SemaphoreSlim materialisationLock = materialisationLocks.GetOrAdd(identity, _ => new SemaphoreSlim(1, 1));
            await materialisationLock.WaitAsync();
            try
            {
                // Commit only the replica in a separate scope. The caller's context can already contain
                // a partly-built group, and saving it here would break that handler's transaction boundary.
                await using (AsyncServiceScope scope = _serviceProvider.CreateAsyncScope())
                {
                    var repository = scope.ServiceProvider.GetRequiredService<CharacterRepository>();
                    CharacterModel characterModel = await repository.GetCharacterAsync(identity.Id, identity.RealmId);
                    if (characterModel == null)
                    {
                        apiCharacter ??= await _characterApiClient.GetCharacterAsync(identity.ToAPIIdentity());
                        if (apiCharacter == null)
                            return null;

                        repository.AddCharacter(apiCharacter.ToDatabaseCharacter());
                        var context = scope.ServiceProvider.GetRequiredService<GroupContext>();
                        await context.SaveChangesAsync();
                    }
                }

                return await _characterRepository.GetCharacterAsync(identity.Id, identity.RealmId);
            }
            finally
            {
                materialisationLock.Release();
            }
        }

        private Character InitialiseCharacter(CharacterModel model)
        {
            var character = _serviceProvider.GetRequiredService<Character>();
            character.Initialise(model);
            _characterCache.Add(character.Identity, character);
            _characterNameCache.Add(character.IdentityName, character);
            return character;
        }
    }
}
