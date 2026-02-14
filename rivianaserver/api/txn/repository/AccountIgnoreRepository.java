package au.com.riviana.rivianaserver.api.txn.repository;

import java.util.List;
import java.util.UUID;

import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.data.jpa.repository.Query;
import org.springframework.data.repository.query.Param;

import au.com.riviana.rivianaserver.api.txn.entities.AccountIgnore;
import au.com.riviana.rivianaserver.api.txn.entities.AccountIgnoreId;
import au.com.riviana.rivianaserver.api.web.dtoModels.AccountIgnoreSourceDto;

public interface AccountIgnoreRepository extends JpaRepository<AccountIgnore, AccountIgnoreId> {

  @Query("""
      select new au.com.riviana.rivianaserver.api.web.dtoModels.AccountIgnoreSourceDto(
          ai.sourceCharacterId,
          c.name,
          ai.id.ignoredAccountId
      )
      from AccountIgnore ai
      join PlayerCharacter c on c.characterId = ai.sourceCharacterId
      where ai.id.accountId = :accountId
      order by c.name
      """)
  List<AccountIgnoreSourceDto> findSourceIgnores(@Param("accountId") UUID accountId);

  @Query("""
      select distinct c.characterId
      from AccountIgnore ai
      join PlayerCharacter c on c.accountId = ai.id.ignoredAccountId
      where ai.id.accountId = :accountId
      """)
  List<UUID> findIgnoredCharacterIds(@Param("accountId") UUID accountId);
}
