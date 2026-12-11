
###################
Database deployment
###################

Prerequisites
-------------

SQL Server 2019 or later: the script sets compatibility level 150. The script turns on change data capture, which
tracks the history of each change; that needs Enterprise or Developer edition, or Standard from SQL Server 2016 SP1.

Create the database
-------------------

Run `CreateUpdateDatabase.sql`_ unedited with sqlcmd variables (its header lists them):

- ``DATABASE_NAME``, the database to create or upgrade, and for a new database ``DATABASE_DIRECTORY``, the data
  folder with a trailing slash;
- the volume's scale, ``XY_SCALE_NM`` (nm per mosaic pixel) and ``Z_SCALE_NM`` (section thickness in nm), for RC1
  ``XY_SCALE_NM=2.176 Z_SCALE_NM=70``.

A missing variable stops the script before it changes anything. See :doc:`../../deployment/sql` (New volume
databases).

The same script upgrades an existing database; rerun it after pulling a new version.

When this is complete you need to ensure the following users have been created.
   **<Annotation Account>** - Either an ActiveDirectory, IIS application identity, or local SQL account that the web service application pool can be configured to use to talk to the database.  Must have write access to the database.

.. _CreateUpdateDatabase.sql: https://github.com/jamesra/Viking/blob/dev/Servers/SQL/DatabaseCreateUpdate/CreateUpdateDatabase.sql
