package au.com.riviana.rivianaserver.api.web.dtoModels;

import java.util.List;

/**
 * World drop DTOs used for ground loot.
 *
 * dropId is a UUID string (server stores BINARY(16)).
 */
public final class WorldDropDtos {

  private WorldDropDtos() {}

  /** Server/SERVICE-only request to spawn drops for an enemy death. */
  public record SpawnWorldDropsRequest(
      String enemyId,
      String enemyInstanceId,
      int enemyLevel,
      String ownerCharacterId,
      float x,
      float y,
      float z
  ) {}

  /** Response containing drops that were created (useful for debugging tooling). */
  public record SpawnWorldDropsResponse(
      List<WorldDropDto> drops
  ) {}

  /** Player request to loot a drop. */
  public record LootWorldDropRequest(
      String characterId
  ) {}

  /** A drop pile on the ground. */
  public record WorldDropDto(
      String dropId,
      String worldId,
      float x,
      float y,
      float z,
      String state,
      String ownerCharacterId,
      List<WorldDropItemDto> items
  ) {}

  /** Items inside the pile (usually 1 item for scattered-diablo style). */
  public record WorldDropItemDto(
      long itemId,
      long quantity,
      String name,
      String iconAddress,
      String prefabAddress,
      int rarityId
  ) {}
}
