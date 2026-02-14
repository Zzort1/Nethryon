package au.com.riviana.rivianaserver.service.loot;

import java.util.List;
import java.util.UUID;

/**
 * Server-side loot rolling.
 */
public interface LootRoller {

  record RolledLootItem(long itemId, long quantity) {}

  List<RolledLootItem> roll(String enemyId, int enemyLevel, UUID ownerCharacterId);
}
