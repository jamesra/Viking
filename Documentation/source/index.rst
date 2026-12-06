.. Viking Documentation master file.

.. image::  Banner.jpg 
   :alt: Electron micrograph of tissue overlaid with Viking annotations: colored circles mark labelled cells and synapses.
   :width: 768
   :align: center

#################################
Welcome to Viking's Documentation
#################################


Viking is a multi-user web-based collaborative management system for images and volumes which allows users to view multi-terabyte datasets,
annotate images with their own annotation schema, and summarize the results. Viking was developed by James Anderson at the `Marc Lab`_ for
use with the first retinal connectome which was assembled using `SSTEM and Computation Molecular Phenotyping`_

Viking's role begins after images are collected and registered into a volume.  The Marc Lab uses `Nornir`_ to build our volumes.

Viking Client Installation
==========================

Viking requires the following:
   * Windows 7+ 
   * `.NET Framework 4.8`_
   * `XNA 4.0 Framework Redistributable`_
   * A dedicated GPU.  Intel chips with embedded graphics also work.
   * An internet connection
   
**Note for IT Administrators:** Viking's installer is signed by the University of Utah. 
Adding Viking's `public key`_ as a trusted publisher allows users to install Viking without administrator rights.

`Click here to install the Viking client`_
^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^

Contents 
========

.. toctree::
   :maxdepth: 2

   User Documentation <Client/toctree>
   Exporting Data <export/toctree>
   Developer Documentation <developerdocs/toctree>
   Server Operation Documentation <server/toctree>
   Deployment <deployment/toctree>
   About <about>
   Decision Records (explanation) <decisions/index>
   
Account creation
================

Accounts are only required to write to the database.  Read-only access via Viking may be done anonymously.

Create accounts and do some basic visualization on the `visualization site`_

.. image::  Footer_V2.jpg  
   :alt: Three-dimensional renderings of reconstructed neurons: a single cell with its synapses on the left and a dense network of many cells on the right.
   :width: 768
   :align: center
   
Indices and tables
==================

* :ref:`genindex`
* :ref:`search`

.. _Papers: 
.. _Click here to install the Viking client: http://codepharm.net/Software/Viking4/setup.exe
.. _Marc Lab : http://marclab.org/
.. _Marc Lab Papers: http://marclab.org/science/papers/
.. _Nornir: http://nornir.github.io
.. _SSTEM and Computation Molecular Phenotyping: http://www.plosbiology.org/article/info%3Adoi%2F10.1371%2Fjournal.pbio.1000074#abstract0
.. _visualization site: https://sbfsem-tools.com/
.. _.NET Framework 4.8: https://dotnet.microsoft.com/en-us/download/dotnet-framework/net48
.. _XNA 4.0 Framework Redistributable: http://codepharm.net/XNA Framework 4.0 Redist.msi
.. _public key: https://codepharm.net/Software/Viking4/VikingPublicKey.cer