import { useEffect, useRef, useState } from 'react';
import { ActivityIndicator, Alert, Image, Pressable, ScrollView, StyleSheet, Text, TextInput, View } from 'react-native';
import { router } from 'expo-router';
import * as ImagePicker from 'expo-image-picker';
import { useQueryClient } from '@tanstack/react-query';
import { extractErrorMessage, isNetworkError } from '../../../src/api/client';
import { submitIncidentReport } from '../../../src/api/incidents';
import { useIncidentSync } from '../../../src/offline/IncidentSyncContext';
import type { IncidentPhoto } from '../../../src/offline/incidentQueue';
import { toSendablePhoto } from '../../../src/offline/pickedPhoto';
import { IncidentSeverity, IncidentSeverityLabels, type IncidentReportDto } from '../../../src/types/incidents';
import { colors } from '../../../src/theme/colors';

const SEVERITIES: IncidentSeverity[] = [
  IncidentSeverity.Low,
  IncidentSeverity.Medium,
  IncidentSeverity.High,
  IncidentSeverity.Critical,
];

// The server's own limits. A report that was saved offline can't be corrected any more when the server
// gets to see it, so it has to be acceptable from the start.
const MAX_LENGTH = { title: 200, location: 200, description: 2000 };

export default function CreateIncidentScreen() {
  const queryClient = useQueryClient();
  const { queueIncident } = useIncidentSync();
  const [title, setTitle] = useState('');
  const [location, setLocation] = useState('');
  const [description, setDescription] = useState('');
  const [severity, setSeverity] = useState<IncidentSeverity>(IncidentSeverity.Low);
  const [photo, setPhoto] = useState<IncidentPhoto | null>(null);
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  // When Submit was first pressed. It stays the same if it has to be pressed again after an error, so
  // that the server can tell it's the same report in case the first one did arrive.
  const occurredAtUtc = useRef<string | null>(null);
  // The answer can come when this screen has been left, and even when someone else has signed in. Then it
  // mustn't close or show anything.
  const isOpen = useRef(false);
  useEffect(() => {
    isOpen.current = true;
    return () => {
      isOpen.current = false;
    };
  }, []);
  const isComplete = [title, location, description].every((text) => text.trim());

  function attachPicked(result: ImagePicker.ImagePickerResult) {
    if (result.canceled || result.assets.length === 0) return;
    const picked = toSendablePhoto(result.assets[0], 'incident');
    if (picked) {
      setPhoto(picked);
    } else {
      Alert.alert("This photo can't be attached", 'Only JPEG and PNG photos of up to 10 MB can be sent. Please choose or take another one.');
    }
  }

  async function takePhoto() {
    const permission = await ImagePicker.requestCameraPermissionsAsync();
    if (!permission.granted) {
      Alert.alert('Camera permission is required to attach a photo.');
      return;
    }
    attachPicked(await ImagePicker.launchCameraAsync({ mediaTypes: ['images'], quality: 0.6 }));
  }

  async function choosePhoto() {
    const permission = await ImagePicker.requestMediaLibraryPermissionsAsync();
    if (!permission.granted) {
      Alert.alert('Photo library permission is required to attach a photo.');
      return;
    }
    attachPicked(
      await ImagePicker.launchImageLibraryAsync({
        mediaTypes: ['images'],
        quality: 0.6,
        // Otherwise an iPhone hands over its photos as HEIC, which the server doesn't accept.
        preferredAssetRepresentationMode: ImagePicker.UIImagePickerPreferredAssetRepresentationMode.Compatible,
      }),
    );
  }

  async function handleSubmit() {
    if (!isComplete) {
      setError('Please fill in all fields.');
      return;
    }
    setError(null);
    setIsSubmitting(true);

    occurredAtUtc.current ??= new Date().toISOString();
    const request = { title, description, severity, location, occurredAtUtc: occurredAtUtc.current };

    try {
      const created = await submitIncidentReport(request);
      if (photo) {
        // Sent from the queue, so that it's sent again if that fails.
        await queueIncident(request, photo, created.id).catch(() => {
          if (!isOpen.current) return;
          Alert.alert(
            'Photo not attached',
            "Your report was sent, but this phone couldn't save its photo. You can add one in the web portal.",
          );
        });
      }
      if (isOpen.current) {
        // Shows it in the list right away. Loading that again can take a while on a slow connection.
        queryClient.setQueryData<IncidentReportDto[]>(['incidents', 'mine'], (reports) =>
          reports && [created, ...reports.filter((report) => report.id !== created.id)],
        );
        router.back();
      }
      void queryClient.invalidateQueries({ queryKey: ['incidents', 'mine'] });
    } catch (err) {
      // Nobody would see the error if this screen has been left, so the report is kept then too.
      if (isNetworkError(err) || !isOpen.current) {
        // No connectivity - this is the whole point of the offline flow: a site worker
        // underground or otherwise out of signal can still file a report right now and trust
        // it'll reach the server once a connection comes back, instead of losing it.
        try {
          await queueIncident(request, photo);
        } catch {
          setError("There is no connection, and this phone couldn't save the report. It may be out of storage space.");
          return;
        }
        if (!isOpen.current) return;
        Alert.alert(
          'Saved offline',
          "No connection right now — this report will be sent automatically once you're back online with the app open.",
        );
        router.back();
      } else {
        setError(extractErrorMessage(err));
      }
    } finally {
      setIsSubmitting(false);
    }
  }

  return (
    // "handled": otherwise the first tap on a button only closes the keyboard.
    <ScrollView style={styles.container} contentContainerStyle={styles.content} keyboardShouldPersistTaps="handled">
      <Text style={styles.label}>Title</Text>
      <TextInput
        style={styles.input}
        value={title}
        onChangeText={setTitle}
        maxLength={MAX_LENGTH.title}
        placeholder="e.g. Loose handrail"
      />

      <Text style={styles.label}>Severity</Text>
      <View style={styles.severityRow}>
        {SEVERITIES.map((option) => (
          <Pressable
            key={option}
            style={[styles.severityChip, severity === option && styles.severityChipActive]}
            onPress={() => setSeverity(option)}
          >
            <Text style={[styles.severityChipText, severity === option && styles.severityChipTextActive]}>
              {IncidentSeverityLabels[option]}
            </Text>
          </Pressable>
        ))}
      </View>

      <Text style={styles.label}>Location</Text>
      <TextInput
        style={styles.input}
        value={location}
        onChangeText={setLocation}
        maxLength={MAX_LENGTH.location}
        placeholder="e.g. Crusher house"
      />

      <Text style={styles.label}>Description</Text>
      <TextInput
        style={[styles.input, styles.multiline]}
        value={description}
        onChangeText={setDescription}
        maxLength={MAX_LENGTH.description}
        multiline
        placeholder="What happened?"
      />

      <Text style={styles.label}>Photo (optional)</Text>
      {photo ? (
        <View>
          <Image source={{ uri: photo.uri }} style={styles.photoPreview} />
          <Pressable onPress={() => setPhoto(null)}>
            <Text style={styles.removePhoto}>Remove photo</Text>
          </Pressable>
        </View>
      ) : (
        <View style={styles.photoButtonRow}>
          <Pressable style={styles.photoButton} onPress={() => void takePhoto()}>
            <Text style={styles.photoButtonText}>Take Photo</Text>
          </Pressable>
          <Pressable style={styles.photoButton} onPress={() => void choosePhoto()}>
            <Text style={styles.photoButtonText}>Choose from Library</Text>
          </Pressable>
        </View>
      )}

      {error ? <Text style={styles.error}>{error}</Text> : null}

      <Pressable
        style={[styles.button, (!isComplete || isSubmitting) && styles.buttonDisabled]}
        disabled={!isComplete || isSubmitting}
        onPress={() => void handleSubmit()}
      >
        {isSubmitting ? <ActivityIndicator color="#fff" /> : <Text style={styles.buttonText}>Submit Report</Text>}
      </Pressable>
    </ScrollView>
  );
}

const styles = StyleSheet.create({
  container: { flex: 1, backgroundColor: colors.card },
  content: { padding: 20 },
  label: { fontSize: 14, fontWeight: '600', marginTop: 16, marginBottom: 6, color: '#333' },
  input: { borderWidth: 1, borderColor: '#ccc', borderRadius: 8, paddingHorizontal: 12, paddingVertical: 10, fontSize: 15 },
  multiline: { minHeight: 100, textAlignVertical: 'top' },
  severityRow: { flexDirection: 'row', flexWrap: 'wrap', gap: 8 },
  severityChip: { paddingHorizontal: 14, paddingVertical: 8, borderRadius: 20, borderWidth: 1, borderColor: colors.ink900 },
  severityChipActive: { backgroundColor: colors.ink900 },
  severityChipText: { color: colors.ink900, fontWeight: '600', fontSize: 13 },
  severityChipTextActive: { color: '#fff' },
  photoButtonRow: { flexDirection: 'row', gap: 10 },
  photoButton: {
    flex: 1,
    borderWidth: 1,
    borderColor: colors.ink900,
    borderRadius: 8,
    paddingVertical: 12,
    alignItems: 'center',
  },
  photoButtonText: { color: colors.ink900, fontWeight: '600', fontSize: 13 },
  photoPreview: { width: '100%', height: 200, borderRadius: 8, marginTop: 4 },
  removePhoto: { color: colors.error, marginTop: 8, fontSize: 13, fontWeight: '600' },
  error: { color: colors.error, marginTop: 12 },
  button: { backgroundColor: colors.ink900, borderRadius: 8, paddingVertical: 14, alignItems: 'center', marginTop: 24, marginBottom: 40 },
  buttonDisabled: { opacity: 0.6 },
  buttonText: { color: '#fff', fontSize: 16, fontWeight: '600' },
});
