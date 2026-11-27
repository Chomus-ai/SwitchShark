USING THE SCRIPTS
The package contains Shoal and ShoalManager scripts.  ShoalManager is the spawner, and needs to be attached to an empty GameObject. The fish will spawn around
this GameObject. Drag your terrain object into the Terrain field in the inspector, drag your fish prefab into the Fish Prefab field (the fish prefab must have the 
Shoal script attached to it in order to work properly), input the water level y-value into the Water Level field , the swim limits (the y limit is not important, as it will be determined by the terrain
level and water level) and set Num Fish to be the number of fish you want spawned.  Finally, set the minimum and maximum speed.  You can ignore the other fields, as 
they will be controlled by the script.  You can also ignore the settings in the Shoal script, as they are also controlled within the script.

The attack.cs and PlayerHealth.cs scripts are used in the attack demo.  The PlayerHealth script goes on to the player game object (the player needs to be tagged as MainCamera for the attack script to work).
The attack script works with animation events (damage is dealt at a specific animation frame).  These scripts are intended for the demo, but may be useful elsewhere.

