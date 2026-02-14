package au.com.riviana.rivianaserver.api.txn.repository;

import au.com.riviana.rivianaserver.api.txn.entities.CharacterWallet;
import au.com.riviana.rivianaserver.api.txn.entities.CharacterWalletId;
import org.springframework.data.jpa.repository.JpaRepository;

import java.util.List;
import java.util.UUID;

public interface CharacterWalletRepository extends JpaRepository<CharacterWallet, CharacterWalletId> {
  List<CharacterWallet> findAllByIdCharacterId(UUID characterId);
}
