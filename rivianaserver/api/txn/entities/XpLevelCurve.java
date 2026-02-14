package au.com.riviana.rivianaserver.api.txn.entities;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.Id;
import jakarta.persistence.Table;
import lombok.Data;

@Data
@Entity
@Table(name = "xp_level_curve", catalog = "game_ref") 
public class XpLevelCurve {
  @Id @Column private int level;
  @Column(name="xp_to_next") private int xpToNext;
}
