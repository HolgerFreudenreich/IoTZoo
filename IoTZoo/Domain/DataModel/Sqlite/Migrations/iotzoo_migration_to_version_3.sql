-- Dashboard items are independent entries; the lookup index deliberately permits repeated topics.
create index if not exists index_dashboard_item_dashboard_topic on dashboard_item (dashboard_id, known_topic_id);

update db_version set version_number = 3;
