package au.com.riviana.rivianaserver.service.loot;

import au.com.riviana.rivianaserver.api.web.dtoModels.WorldDropDtos.WorldDropDto;

import java.util.List;
import java.util.UUID;

public interface WorldDropService {

  List<WorldDropDto> spawnEnemyDrops(
      String worldId,
      String enemyId,
      String enemyInstanceId,
      int enemyLevel,
      UUID ownerCharacterId,
      float x,
      float y,
      float z
  );

  List<WorldDropDto> listDropsInRange(String worldId, UUID ownerCharacterId, float x, float y, float z, float radius);

  void lootDrop(UUID dropId, UUID characterId);
}
