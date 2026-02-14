package au.com.riviana.rivianaserver.api.txn.entities;


import java.time.LocalDateTime;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.Id;
import jakarta.persistence.Table;

@Entity
@Table(name = "character_camera_state")
public class CameraStateRow {

    @Id
    @Column(name = "character_id", length = 36, nullable = false)
    private String characterId;

    @Column(name = "pos_x", nullable = false) private float posX;
    @Column(name = "pos_y", nullable = false) private float posY;
    @Column(name = "pos_z", nullable = false) private float posZ;

    @Column(name = "rot_x", nullable = false) private float rotX;
    @Column(name = "rot_y", nullable = false) private float rotY;
    @Column(name = "rot_z", nullable = false) private float rotZ;
    @Column(name = "rot_w", nullable = false) private float rotW;

    @Column(name = "fov",   nullable = false) private float fov;

    @Column(name = "updated_utc", insertable = false, updatable = false)
    private LocalDateTime updatedUtc;

    public CameraStateRow() {}

    public CameraStateRow(String characterId, float posX, float posY, float posZ,
                          float rotX, float rotY, float rotZ, float rotW, float fov) {
        this.characterId = characterId;
        this.posX = posX; this.posY = posY; this.posZ = posZ;
        this.rotX = rotX; this.rotY = rotY; this.rotZ = rotZ; this.rotW = rotW;
        this.fov = fov;
    }

    // getters/setters …
    public String getCharacterId() { return characterId; }
    public void setCharacterId(String id) { this.characterId = id; }
    public float getPosX() { return posX; }  public void setPosX(float v){ posX=v; }
    public float getPosY() { return posY; }  public void setPosY(float v){ posY=v; }
    public float getPosZ() { return posZ; }  public void setPosZ(float v){ posZ=v; }
    public float getRotX() { return rotX; }  public void setRotX(float v){ rotX=v; }
    public float getRotY() { return rotY; }  public void setRotY(float v){ rotY=v; }
    public float getRotZ() { return rotZ; }  public void setRotZ(float v){ rotZ=v; }
    public float getRotW() { return rotW; }  public void setRotW(float v){ rotW=v; }
    public float getFov()  { return fov;  }  public void setFov(float v){ fov=v;  }
    public LocalDateTime getUpdatedUtc() { return updatedUtc; }
}
 