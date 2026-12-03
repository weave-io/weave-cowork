-- A post's client id: the id the browser gives a message before sending it, so a send that is repeated (its answer was lost, the person
-- pressed "Try again") is the same post, not a second one (like Discord's nonce). It comes from the MessagePosted event, so a rebuild keeps
-- it, and it is remembered for as long as the post (decided 3 December 2026). Unique per author: two people's browsers may pick the same one.
ALTER TABLE posts ADD COLUMN client_id TEXT;
CREATE UNIQUE INDEX posts_client_id ON posts(author_id, client_id) WHERE client_id IS NOT NULL;
