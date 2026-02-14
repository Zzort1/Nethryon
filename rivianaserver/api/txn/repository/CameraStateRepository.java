package au.com.riviana.rivianaserver.api.txn.repository;

import au.com.riviana.rivianaserver.api.txn.entities.CameraStateRow;

import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.stereotype.Repository;

@Repository
public interface CameraStateRepository extends JpaRepository<CameraStateRow, String> {
    // JpaRepository already gives you findById(id) and save(entity)
}
