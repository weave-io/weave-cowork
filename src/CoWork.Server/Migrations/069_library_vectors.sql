-- Library (docs/build/library.md, slice 7): vectors for cards and documents, from the embedding model the server runs itself. Part of the views,
-- never events: a card's vector belongs to the Catalogue (emptied and made again with it on a rebuild), a document's to the search index. The
-- vectoriser (VectorFiller) makes a missing one after the projection; until then the card or document is found by its words alone.

-- A card's vector, from its source's title, its topics and its facts. Goes with its card.
CREATE TABLE catalogue_vectors (
  card_n INTEGER PRIMARY KEY REFERENCES catalogue_cards(n) ON DELETE CASCADE,
  model TEXT NOT NULL,                         -- which model made it: one from another model is made again, never compared
  vector BLOB NOT NULL                         -- little-endian 32-bit floats, of length 1
);

-- Whatever changes what a card says makes its vector stale, so the vectoriser makes it again: its facts, its topics (and their names), its
-- source's title. Triggers, so every way the catalogue changes a card (filing, correcting, withdrawing, renaming topics) is covered.
CREATE TRIGGER catalogue_vectors_fact_added AFTER INSERT ON catalogue_facts BEGIN
  DELETE FROM catalogue_vectors WHERE card_n = NEW.card_n;
END;
CREATE TRIGGER catalogue_vectors_fact_changed AFTER UPDATE OF text, card_n ON catalogue_facts BEGIN
  DELETE FROM catalogue_vectors WHERE card_n IN (OLD.card_n, NEW.card_n);
END;
CREATE TRIGGER catalogue_vectors_fact_removed AFTER DELETE ON catalogue_facts BEGIN
  DELETE FROM catalogue_vectors WHERE card_n = OLD.card_n;
END;
CREATE TRIGGER catalogue_vectors_topic_added AFTER INSERT ON catalogue_card_topics BEGIN
  DELETE FROM catalogue_vectors WHERE card_n = NEW.card_n;
END;
CREATE TRIGGER catalogue_vectors_topic_removed AFTER DELETE ON catalogue_card_topics BEGIN
  DELETE FROM catalogue_vectors WHERE card_n = OLD.card_n;
END;
CREATE TRIGGER catalogue_vectors_topic_renamed AFTER UPDATE OF name ON catalogue_topics BEGIN
  DELETE FROM catalogue_vectors WHERE card_n IN (SELECT card_n FROM catalogue_card_topics WHERE project_id = NEW.project_id AND key = NEW.key);
END;
CREATE TRIGGER catalogue_vectors_title_given AFTER INSERT ON catalogue_titles BEGIN
  DELETE FROM catalogue_vectors WHERE card_n IN (SELECT card_n FROM catalogue_sources WHERE kind = 'thread' AND ref_id = NEW.thread_id);
END;
CREATE TRIGGER catalogue_vectors_title_changed AFTER UPDATE OF title ON catalogue_titles BEGIN
  DELETE FROM catalogue_vectors WHERE card_n IN (SELECT card_n FROM catalogue_sources WHERE kind = 'thread' AND ref_id = NEW.thread_id);
END;

-- A document's vector (search's `document` kind), from its title and its latest named version's text. Goes with its search document; a newer
-- named version deletes it (SearchProjection), and the vectoriser makes it again.
CREATE TABLE search_vectors (
  doc_id INTEGER PRIMARY KEY REFERENCES search_docs(id) ON DELETE CASCADE,
  model TEXT NOT NULL,
  vector BLOB NOT NULL
);
