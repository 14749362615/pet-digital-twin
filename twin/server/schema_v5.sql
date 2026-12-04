CREATE TABLE pet_photo_creations (
 user_id TEXT NOT NULL REFERENCES users ON DELETE CASCADE,
 request_id TEXT NOT NULL, fingerprint TEXT NOT NULL,
 pet_id TEXT NOT NULL UNIQUE REFERENCES pets ON DELETE CASCADE,
 PRIMARY KEY(user_id,request_id)
);
ALTER TABLE assets ADD COLUMN start_pose TEXT;
CREATE INDEX ready_standing_pets ON assets(pet_id)
 WHERE active=1 AND status='approved' AND kind='animation' AND start_pose='standing';
