package au.com.riviana.rivianaserver.api.txn.repository;

import java.util.List;
import java.util.UUID;

import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.data.jpa.repository.Modifying;
import org.springframework.data.jpa.repository.Query;
import org.springframework.data.repository.query.Param;

import au.com.riviana.rivianaserver.api.txn.entities.CharacterEffectiveStatsView;
import au.com.riviana.rivianaserver.api.txn.entities.PlayerCharacter;
import au.com.riviana.rivianaserver.api.web.dtoModels.CharacterSummaryDto;

public interface CharacterRepository extends JpaRepository<PlayerCharacter, UUID> {

  // adjust any custom queries to accept UUID too
  @Query("""
         select new au.com.riviana.rivianaserver.api.txn.entities.CharacterEffectiveStatsView(
             c.characterId, c.level, c.xp, c.hpMult, c.atkMult, c.defMult, c.hpCurrent
         )
         from PlayerCharacter c
         where c.characterId = :id
         """)
  CharacterEffectiveStatsView findStats(@Param("id") UUID id);

  List<PlayerCharacter> findAllByAccountId(UUID accountId);
  List<CharacterSummaryDto> findAllByAccountIdOrderByCreatedUtcAsc(UUID accountId);
  boolean existsByNameIgnoreCase(String name);
  java.util.Optional<PlayerCharacter> findByNameIgnoreCase(String name);

  @Query("select c.accountId from PlayerCharacter c where c.characterId = :id")
  UUID findAccountIdByCharacterId(@Param("id") UUID id);

  /** Authz helper: verify a character belongs to the authenticated account. */
  boolean existsByCharacterIdAndAccountId(UUID characterId, UUID accountId);

  /**
   * Apply a batched progress snapshot in an idempotent way.
   *
   * If the (sessionId, sequence) pair is older than or equal to the last applied for the same session,
   * this update is a no-op (returns 0) and the caller should simply return the current DB state.
   */
  @Modifying(clearAutomatically = true, flushAutomatically = true)
  @Query("""
      update PlayerCharacter c
         set c.level = :level,
             c.xp = :xp,
             c.progressSessionId = :sessionId,
             c.progressSequence = :sequence
       where c.characterId = :id
         and (
              c.progressSessionId is null
           or c.progressSessionId <> :sessionId
           or c.progressSequence < :sequence
         )
      """)
  int applyProgressFlush(@Param("id") UUID id,
                         @Param("sessionId") String sessionId,
                         @Param("sequence") long sequence,
                         @Param("level") int level,
                         @Param("xp") int xp);
  
}
